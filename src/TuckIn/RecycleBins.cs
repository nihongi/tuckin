using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace TuckIn;

/// <summary>One deleted item in a drive's Recycle Bin: its $I record and its $R data.</summary>
internal sealed record RecycledItem(string InfoPath, string DataPath, string OriginalPath, long Size, DateTime Deleted);

/// <summary>A drive's Recycle Bin (the current user's part of it) and the maximum size set for it.</summary>
internal sealed class DriveRecycleBin
{
    public required string Drive { get; init; }            // "J:"
    public required string Label { get; init; }
    /// <summary>The "custom size" of the drive's Recycle Bin in Windows, or null when none is set or the bin is off.</summary>
    public long? Limit { get; init; }
    public required IReadOnlyList<RecycledItem> Items { get; init; } // oldest first
    public long Size => Items.Sum(i => i.Size);
    public long Over => Limit is { } limit ? Math.Max(0, Size - limit) : 0;

    /// <summary>The oldest items whose removal brings the bin within its limit (none when it is within it).</summary>
    public IReadOnlyList<RecycledItem> OldestOverLimit()
    {
        var list = new List<RecycledItem>();
        if (Limit is not { } limit) return list;
        long size = Size;
        foreach (var item in Items)
        {
            if (size <= limit) break;
            list.Add(item);
            size -= item.Size;
        }
        return list;
    }
}

/// <summary>
/// Reads the Recycle Bins of the local drives from their $I records, the way Windows keeps them:
/// X:\$RECYCLE.BIN\&lt;user SID&gt;\ on NTFS, X:\$RECYCLE.BIN\ itself on FAT and exFAT drives.
/// Each deleted item is a $I file (size, time, original path) and a $R file or folder with the data.
/// </summary>
internal static class RecycleBins
{
    public static List<DriveRecycleBin> Scan()
    {
        var bins = new List<DriveRecycleBin>();
        string sid = WindowsIdentity.GetCurrent().User?.Value ?? "";
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable) || !drive.IsReady) continue;
            string root = drive.RootDirectory.FullName;              // "J:\"
            string fat = Path.Combine(root, "$RECYCLE.BIN");
            string folder = drive.DriveFormat.StartsWith("FAT", StringComparison.OrdinalIgnoreCase) || drive.DriveFormat.Equals("exFAT", StringComparison.OrdinalIgnoreCase)
                ? fat
                : Path.Combine(fat, sid);
            string label;
            try { label = drive.VolumeLabel; } catch (IOException) { label = ""; }
            bins.Add(new DriveRecycleBin
            {
                Drive = root.TrimEnd('\\'),
                Label = label,
                Limit = ReadLimit(root),
                Items = ReadItems(folder),
            });
        }
        return bins;
    }

    private static List<RecycledItem> ReadItems(string folder)
    {
        var items = new List<RecycledItem>();
        IEnumerable<string> infos;
        try
        {
            if (!Directory.Exists(folder)) return items;
            infos = Directory.EnumerateFiles(folder, "$I*").ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return items;
        }
        foreach (var info in infos)
        {
            string data = Path.Combine(folder, "$R" + Path.GetFileName(info)[2..]);
            if (!File.Exists(data) && !Directory.Exists(data)) continue; // nothing to free
            try
            {
                byte[] b = File.ReadAllBytes(info);
                if (b.Length < 24) continue;
                long version = BitConverter.ToInt64(b, 0);
                long size = BitConverter.ToInt64(b, 8);
                var deleted = DateTime.FromFileTime(BitConverter.ToInt64(b, 16));
                string original = version >= 2 && b.Length >= 28
                    ? Encoding.Unicode.GetString(b, 28, Math.Max(0, Math.Min(BitConverter.ToInt32(b, 24) * 2, b.Length - 28))).TrimEnd('\0')
                    : Encoding.Unicode.GetString(b, 24, b.Length - 24).TrimEnd('\0');
                items.Add(new RecycledItem(info, data, original, size, deleted));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // An unreadable record is left alone.
            }
        }
        items.Sort((a, b) => a.Deleted.CompareTo(b.Deleted));
        return items;
    }

    /// <summary>
    /// The maximum size in bytes that Windows keeps for the drive's Recycle Bin (Recycle Bin properties →
    /// custom size), or null when Windows has none saved or deletes there without the Recycle Bin.
    /// </summary>
    private static long? ReadLimit(string root)
    {
        var name = new StringBuilder(64);
        if (!GetVolumeNameForVolumeMountPoint(root, name, name.Capacity)) return null;
        int open = name.ToString().IndexOf('{'), close = name.ToString().IndexOf('}');
        if (open < 0 || close < open) return null;
        string guid = name.ToString()[open..(close + 1)];
        using var key = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\{guid}");
        if (key?.GetValue("MaxCapacity") is not int mb || mb <= 0) return null;
        if (key.GetValue("NukeOnDelete") is int nuke && nuke != 0) return null;
        return mb * 1024L * 1024L;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetVolumeNameForVolumeMountPoint(string mountPoint, StringBuilder volumeName, int length);
}
