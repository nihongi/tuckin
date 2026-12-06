using System.Runtime.InteropServices;

namespace TuckIn;

/// <summary>
/// Small shell icons, shared by every window. Most icons are looked up by extension only
/// (fast, no disk access); files that carry their own icon (.exe, .lnk …), drives and
/// the user's special folders are looked up by their real path.
/// Must be used from the UI thread.
/// </summary>
internal sealed class IconCache
{
    public static IconCache Shared { get; } = new();

    private const int MaxPerFileEntries = 4000;

    private static readonly HashSet<string> PerFileExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".lnk", ".ico", ".url", ".cpl", ".scr", ".msc", ".appref-ms",
    };

    private readonly Dictionary<string, Icon?> _icons = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _specialDirs = BuildSpecialDirs();
    private int _perFileCount;
    private readonly Dictionary<char, int> _driveVersions = new();

    /// <summary>
    /// Makes the drive <paramref name="letter"/> get a new icon key, so its icon is read again (another drive
    /// or card may now have this letter). The old icon stays cached: an image list may still show it.
    /// </summary>
    public void ForgetDrive(char letter)
    {
        letter = char.ToUpperInvariant(letter);
        _driveVersions[letter] = _driveVersions.GetValueOrDefault(letter) + 1;
    }

    /// <summary>A stable key for the icon of this item (usable as an ImageList key).</summary>
    public string KeyFor(string fullPath, bool isDirectory, bool open = false)
    {
        if (isDirectory)
        {
            // Computers and shares get Windows' stock icons, so drawing them never waits on the network.
            if (Network.IsServerPath(fullPath)) return "<server>";
            if (Network.IsShareRoot(fullPath)) return "<share>";
            string trimmed = Path.TrimEndingDirectorySeparator(fullPath);
            if (IsDriveRoot(fullPath))
            {
                // A drive's icon changes with what is in it (a USB drive or card coming in); see ForgetDrive.
                return _driveVersions.TryGetValue(char.ToUpperInvariant(fullPath[0]), out int version)
                    ? $"path:{fullPath}|{version}" : "path:" + fullPath;
            }
            if (_specialDirs.Contains(trimmed)) return "path:" + fullPath;
            return open ? "<dir-open>" : "<dir>";
        }
        string ext = Path.GetExtension(fullPath);
        return PerFileExtensions.Contains(ext) ? "path:" + fullPath : "ext:" + ext;
    }

    public Icon? Get(string fullPath, bool isDirectory, bool open = false)
    {
        string key = KeyFor(fullPath, isDirectory, open);
        if (_icons.TryGetValue(key, out var icon)) return icon;

        if (key.StartsWith("path:", StringComparison.Ordinal) && !isDirectory && ++_perFileCount > MaxPerFileEntries)
        {
            // Keep memory bounded when browsing folders full of executables.
            foreach (var k in _icons.Keys.Where(k => k.StartsWith("path:", StringComparison.Ordinal)).ToList())
            {
                _icons[k]?.Dispose();
                _icons.Remove(k);
            }
            _perFileCount = 1;
        }

        icon = key switch
        {
            "<dir>" => Load("folder", Native.FILE_ATTRIBUTE_DIRECTORY, useAttributes: true, open: false),
            "<dir-open>" => Load("folder", Native.FILE_ATTRIBUTE_DIRECTORY, useAttributes: true, open: true),
            "<server>" => LoadStock(SIID_SERVER),
            "<share>" => LoadStock(SIID_SERVERSHARE),
            _ when key.StartsWith("ext:", StringComparison.Ordinal) =>
                Load("file" + key[4..], Native.FILE_ATTRIBUTE_NORMAL, useAttributes: true, open: false),
            _ => Load(fullPath, 0, useAttributes: false, open: false)
                 ?? Load(isDirectory ? "folder" : "file", isDirectory ? Native.FILE_ATTRIBUTE_DIRECTORY : Native.FILE_ATTRIBUTE_NORMAL, true, false),
        };
        _icons[key] = icon;
        return icon;
    }

    private static Icon? Load(string path, uint attributes, bool useAttributes, bool open)
    {
        var info = new Native.SHFILEINFO();
        uint flags = Native.SHGFI_ICON | Native.SHGFI_SMALLICON;
        if (useAttributes) flags |= Native.SHGFI_USEFILEATTRIBUTES;
        if (open) flags |= Native.SHGFI_OPENICON;
        IntPtr result = Native.SHGetFileInfo(path, attributes, ref info, (uint)Marshal.SizeOf<Native.SHFILEINFO>(), flags);
        if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;
        try
        {
            using var temp = Icon.FromHandle(info.hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            Native.DestroyIcon(info.hIcon);
        }
    }

    private const uint SIID_SERVER = 15, SIID_SERVERSHARE = 51;
    private const uint SHGSI_ICON = 0x100, SHGSI_SMALLICON = 0x1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHSTOCKICONINFO
    {
        public uint cbSize;
        public IntPtr hIcon;
        public int iSysImageIndex;
        public int iIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szPath;
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetStockIconInfo(uint siid, uint flags, ref SHSTOCKICONINFO info);

    private static Icon? LoadStock(uint siid)
    {
        var info = new SHSTOCKICONINFO { cbSize = (uint)Marshal.SizeOf<SHSTOCKICONINFO>() };
        if (SHGetStockIconInfo(siid, SHGSI_ICON | SHGSI_SMALLICON, ref info) != 0 || info.hIcon == IntPtr.Zero) return null;
        try
        {
            using var temp = Icon.FromHandle(info.hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            Native.DestroyIcon(info.hIcon);
        }
    }

    private static bool IsDriveRoot(string path) =>
        Path.GetPathRoot(path) is { } root && string.Equals(Path.TrimEndingDirectorySeparator(root), Path.TrimEndingDirectorySeparator(path), StringComparison.OrdinalIgnoreCase);

    private static HashSet<string> BuildSpecialDirs()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in new[]
                 {
                     Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.DesktopDirectory,
                     Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyMusic,
                     Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyVideos,
                     Environment.SpecialFolder.Favorites,
                 })
        {
            string p = Environment.GetFolderPath(folder);
            if (p.Length > 0) set.Add(Path.TrimEndingDirectorySeparator(p));
        }
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (home.Length > 0)
        {
            foreach (var name in new[] { "Downloads", "Contacts", "Links", "Saved Games", "Searches", "OneDrive" })
                set.Add(Path.Combine(home, name));
        }
        return set;
    }
}
