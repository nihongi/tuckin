using System.Globalization;

namespace TuckIn;

/// <summary>One row of a folder listing.</summary>
internal sealed class FileEntry
{
    public FileEntry(string name, string fullPath, bool isDirectory, long size, DateTime lastWriteTime,
        FileAttributes attributes, bool isParent = false)
    {
        Name = name;
        FullPath = fullPath;
        IsDirectory = isDirectory;
        Size = size;
        LastWriteTime = lastWriteTime;
        Attributes = attributes;
        IsParent = isParent;
        // Folders have no extension (as in Explorer): "v1.2.3" or "Report 2026.11" is one name.
        (BaseName, Extension) = isParent || isDirectory ? (name, "") : SplitName(name);
    }

    public string Name { get; }
    public string FullPath { get; }
    public bool IsDirectory { get; }
    public bool IsParent { get; }
    public long Size { get; }
    public DateTime LastWriteTime { get; }
    public FileAttributes Attributes { get; }

    /// <summary>The part before the last dot. Empty for names such as ".gitignore".</summary>
    public string BaseName { get; }

    /// <summary>The last dot and what follows it, or empty.</summary>
    public string Extension { get; }

    public static (string BaseName, string Extension) SplitName(string name)
    {
        int dot = name.LastIndexOf('.');
        return dot < 0 ? (name, "") : (name[..dot], name[dot..]);
    }

    public static FileEntry FromInfo(FileSystemInfo info) => info is FileInfo f
        ? new FileEntry(f.Name, PathUtil.FromIo(f.FullName), false, f.Length, f.LastWriteTime, f.Attributes)
        : new FileEntry(info.Name, PathUtil.FromIo(info.FullName), true, 0, info.LastWriteTime, info.Attributes);

    public static FileEntry CreateParent(string parentPath, DateTime lastWriteTime) =>
        new("..", parentPath, true, 0, lastWriteTime, FileAttributes.Directory, isParent: true);

    /// <summary>Hidden + System together: protected OS items, hidden like Explorer does by default.</summary>
    public static bool IsProtected(FileAttributes attributes) =>
        (attributes & (FileAttributes.Hidden | FileAttributes.System)) == (FileAttributes.Hidden | FileAttributes.System);

    /// <summary>".." first, then folders, then files; names in Explorer's natural order.</summary>
    public static int Compare(FileEntry a, FileEntry b) => SortOrder.Default.Compare(a, b);
}

internal enum SortKey
{
    Name,
    Extension,
    Size,
    Date,
}

/// <summary>
/// How a folder listing is ordered. ".." stays first and folders stay above files (as in
/// Explorer); within each group items follow the key, then the name in natural order.
/// </summary>
internal readonly record struct SortOrder(SortKey Key, bool Descending)
{
    public static SortOrder Default => new(SortKey.Name, false);

    public int Compare(FileEntry a, FileEntry b)
    {
        if (a.IsParent != b.IsParent) return a.IsParent ? -1 : 1;
        if (a.IsDirectory != b.IsDirectory) return a.IsDirectory ? -1 : 1;
        int c = Key switch
        {
            SortKey.Extension => Native.StrCmpLogicalW(a.Extension, b.Extension),
            SortKey.Size => a.Size.CompareTo(b.Size),
            SortKey.Date => a.LastWriteTime.CompareTo(b.LastWriteTime),
            _ => 0,
        };
        if (c == 0) c = Native.StrCmpLogicalW(a.Name, b.Name);
        return Descending ? -c : c;
    }

    public static string KeyLabel(SortKey key) => key switch
    {
        SortKey.Extension => "拡張子",
        SortKey.Size => "サイズ",
        SortKey.Date => "更新日時",
        _ => "名前",
    };

    /// <summary>For the status bar, such as "更新日時の新しい順".</summary>
    public string Label => Key switch
    {
        SortKey.Size => Descending ? "サイズの大きい順" : "サイズの小さい順",
        SortKey.Date => Descending ? "更新日時の新しい順" : "更新日時の古い順",
        _ => $"{KeyLabel(Key)}の{(Descending ? "降順" : "昇順")}",
    };
}

internal static class Fmt
{
    public static string Size(bool isDirectory, long size) =>
        isDirectory ? "<DIR>" : size.ToString("#,0", CultureInfo.InvariantCulture);

    /// <summary>"2026/11/18  8:12" — the hour is padded with a space so columns line up.</summary>
    public static string Date(DateTime d) =>
        d.ToString("yyyy'/'MM'/'dd", CultureInfo.InvariantCulture) + " " +
        d.Hour.ToString(CultureInfo.InvariantCulture).PadLeft(2) + ":" +
        d.Minute.ToString("00", CultureInfo.InvariantCulture);
}
