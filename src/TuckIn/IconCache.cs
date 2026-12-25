using System.Runtime.InteropServices;

namespace TuckIn;

/// <summary>
/// Small shell icons, shared by every window. Most icons are looked up by extension only
/// (fast, no disk access); files that carry their own icon (.exe, .lnk …), drives and
/// the user's special folders are looked up by their real path.
/// A file's own icon is read in the background, since that opens the file (and, for a shortcut, what it
/// points to): on a shared folder this takes long enough to freeze the window while it scrolls.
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

    /// <summary>Raised on the UI thread with the path of a file whose own icon has been read, so it can be drawn again.</summary>
    public event EventHandler<string>? FileIconLoaded;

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
        return PerFileExtensions.Contains(ext) ? PathKey + fullPath : "ext:" + ext;
    }

    /// <summary>
    /// The icon of this item. For a file with its own icon that has not been read yet, this is the icon of its
    /// type; the file's own is read in the background and announced by <see cref="FileIconLoaded"/>.
    /// </summary>
    public Icon? Get(string fullPath, bool isDirectory, bool open = false)
    {
        string key = KeyFor(fullPath, isDirectory, open);
        bool ownFileIcon = !isDirectory && key.StartsWith(PathKey, StringComparison.Ordinal);
        if (_icons.TryGetValue(key, out var icon)) return icon ?? (ownFileIcon ? TypeIcon(fullPath) : null);
        if (ownFileIcon)
        {
            Request(key);
            return TypeIcon(fullPath);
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
                 ?? Load("folder", Native.FILE_ATTRIBUTE_DIRECTORY, useAttributes: true, open: false),
        };
        _icons[key] = icon;
        return icon;
    }

    /// <summary>The icon of a file's type, by its extension only.</summary>
    private Icon? TypeIcon(string fullPath)
    {
        string key = TypeKeyFor(fullPath);
        if (!_icons.TryGetValue(key, out var icon))
            _icons[key] = icon = Load("file" + key[4..], Native.FILE_ATTRIBUTE_NORMAL, useAttributes: true, open: false);
        return icon;
    }

    /// <summary>The key of the icon of a file's type, shown while the file's own icon is not there.</summary>
    public static string TypeKeyFor(string fullPath) => "ext:" + Path.GetExtension(fullPath);

    /// <summary>Whether the icon with this key is the item's final one (false for a file whose own icon is still being read).</summary>
    public bool IsLoaded(string key) => _icons.TryGetValue(key, out var icon) && icon != null;

    // ---- reading files' own icons in the background ----------------------------------------------

    private const string PathKey = "path:";
    private const int Readers = 3;         // more than one, so a file that does not answer does not hold up the others
    private const int MaxRequests = 500;   // older requests are dropped (and made again when drawn), as after a long scroll

    private readonly object _gate = new();
    private readonly LinkedList<string> _queue = new();                          // keys to read, the latest asked for first
    private readonly Dictionary<string, LinkedListNode<string>> _requested = new(StringComparer.OrdinalIgnoreCase); // queued or being read
    private bool _readersStarted;

    private void Request(string key)
    {
        lock (_gate)
        {
            if (_requested.TryGetValue(key, out var node))
            {
                // Drawn again while waiting: what is in view now comes first. (Not in the list: it is being read.)
                if (node.List == null) return;
                _queue.Remove(node);
                _queue.AddFirst(node);
                return;
            }
            _requested[key] = _queue.AddFirst(key);
            if (_queue.Count > MaxRequests && _queue.Last is { } oldest)
            {
                _queue.RemoveLast();
                _requested.Remove(oldest.Value);
            }
            Monitor.Pulse(_gate);
        }
        if (_readersStarted) return;
        _readersStarted = true;
        var ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        for (int i = 0; i < Readers; i++)
        {
            var thread = new Thread(() => ReadIcons(ui)) { IsBackground = true, Name = "File icons" };
            thread.SetApartmentState(ApartmentState.STA); // icon handlers of other apps expect it
            thread.Start();
        }
    }

    private void ReadIcons(SynchronizationContext ui)
    {
        while (true)
        {
            string key;
            lock (_gate)
            {
                while (_queue.First == null) Monitor.Wait(_gate);
                key = _queue.First.Value;
                _queue.RemoveFirst();
            }
            Icon? icon = null;
            try
            {
                icon = Load(key[PathKey.Length..], 0, useAttributes: false, open: false);
            }
            catch (Exception ex) when (ex is ExternalException or ArgumentException or System.ComponentModel.Win32Exception)
            {
                // The icon of the file's type stays.
            }
            try
            {
                ui.Post(_ => FileIconRead(key, icon), null);
            }
            catch (InvalidOperationException)
            {
                return; // TuckIn is closing
            }
        }
    }

    private void FileIconRead(string key, Icon? icon)
    {
        lock (_gate) _requested.Remove(key);
        if (++_perFileCount > MaxPerFileEntries)
        {
            // Keep memory bounded when browsing folders full of executables.
            foreach (var k in _icons.Keys.Where(k => k.StartsWith(PathKey, StringComparison.Ordinal)).ToList())
            {
                _icons[k]?.Dispose();
                _icons.Remove(k);
            }
            _perFileCount = 1;
        }
        _icons[key] = icon; // null when it could not be read: the icon of its type stays, without trying again
        if (icon != null) FileIconLoaded?.Invoke(this, key[PathKey.Length..]);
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
