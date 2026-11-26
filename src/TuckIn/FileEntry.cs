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
        (BaseName, Extension) = isParent ? (name, "") : SplitName(name);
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
        ? new FileEntry(f.Name, f.FullName, false, f.Length, f.LastWriteTime, f.Attributes)
        : new FileEntry(info.Name, info.FullName, true, 0, info.LastWriteTime, info.Attributes);

    public static FileEntry CreateParent(string parentPath, DateTime lastWriteTime) =>
        new("..", parentPath, true, 0, lastWriteTime, FileAttributes.Directory, isParent: true);

    /// <summary>Hidden + System together: protected OS items, hidden like Explorer does by default.</summary>
    public static bool IsProtected(FileAttributes attributes) =>
        (attributes & (FileAttributes.Hidden | FileAttributes.System)) == (FileAttributes.Hidden | FileAttributes.System);

    /// <summary>".." first, then folders, then files; names in Explorer's natural order.</summary>
    public static int Compare(FileEntry a, FileEntry b)
    {
        if (a.IsParent != b.IsParent) return a.IsParent ? -1 : 1;
        if (a.IsDirectory != b.IsDirectory) return a.IsDirectory ? -1 : 1;
        return Native.StrCmpLogicalW(a.Name, b.Name);
    }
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
