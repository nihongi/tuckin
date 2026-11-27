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

    /// <summary>".." first, then folders, then files; names in Explorer's natural order.</summary>
    public static int Compare(FileEntry a, FileEntry b) => SortOrder.Default.Compare(a, b);
}

/// <summary>
/// Which hidden items are listed, as in Explorer: hidden items, and protected operating system
/// items (Hidden + System together), which are shown only while hidden items are.
/// Items with only the System attribute are always shown. One setting for all windows.
/// </summary>
internal readonly record struct Visibility(bool ShowHidden, bool ShowProtected)
{
    /// <summary>The setting in use (the 表示 menu). Searches take a copy when they start.</summary>
    public static Visibility Current { get; set; } = new(true, false);

    public bool IsShown(FileAttributes attributes)
    {
        if ((attributes & FileAttributes.Hidden) == 0) return true;
        if (!ShowHidden) return false;
        return ShowProtected || (attributes & FileAttributes.System) == 0;
    }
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
        SortKey.Extension => T("拡張子", "Extension"),
        SortKey.Size => T("サイズ", "Size"),
        SortKey.Date => T("更新日時", "Date modified"),
        _ => T("名前", "Name"),
    };

    /// <summary>The menu item for a key, with its access key: "名前(&amp;N)" / "&amp;Name".</summary>
    public static string MenuLabel(SortKey key) => key switch
    {
        SortKey.Extension => T("拡張子(&E)", "&Extension"),
        SortKey.Size => T("サイズ(&S)", "&Size"),
        SortKey.Date => T("更新日時(&T)", "Da&te modified"),
        _ => T("名前(&N)", "&Name"),
    };

    /// <summary>For the status bar, such as "更新日時の新しい順" / "date modified (newest first)".</summary>
    public string Label => Key switch
    {
        SortKey.Size => Descending ? T("サイズの大きい順", "size (largest first)") : T("サイズの小さい順", "size (smallest first)"),
        SortKey.Date => Descending ? T("更新日時の新しい順", "date modified (newest first)") : T("更新日時の古い順", "date modified (oldest first)"),
        _ => IsJapanese ? $"{KeyLabel(Key)}の{(Descending ? "降順" : "昇順")}"
            : $"{KeyLabel(Key).ToLowerInvariant()} ({(Descending ? "Z to A" : "A to Z")})",
    };
}

internal static class Fmt
{
    public static string Size(bool isDirectory, long size) =>
        isDirectory ? "<DIR>" : size.ToString("#,0", CultureInfo.InvariantCulture);

    /// <summary>Between the parts of the status bar.</summary>
    public static string Gap => T("　", "   ");

    private static string Count(long n) => n.ToString("#,0", CultureInfo.InvariantCulture);

    private static string Bytes(long n) => T($"{Count(n)} バイト", n == 1 ? "1 byte" : $"{Count(n)} bytes");

    /// <summary>"1.21 MB" as in Explorer (1 KB = 1,024 bytes, three significant digits); small sizes in bytes.</summary>
    public static string ShortSize(long bytes)
    {
        if (bytes < 1024) return Bytes(bytes);
        string[] units = { "KB", "MB", "GB", "TB", "PB" };
        double value = bytes;
        int unit = -1;
        do
        {
            value /= 1024;
            unit++;
        } while (value >= 1000 && unit < units.Length - 1);
        // Cut off rather than round, so 1,023 KB never shows as "1.00 MB".
        double digits = value >= 100 ? 1 : value >= 10 ? 10 : 100;
        value = Math.Floor(value * digits) / digits;
        return value.ToString(value >= 100 ? "0" : value >= 10 ? "0.#" : "0.##", CultureInfo.InvariantCulture) + " " + units[unit];
    }

    /// <summary>The number of items in a folder: "120 個の項目" / "120 items".</summary>
    public static string Items(int count) => T($"{Count(count)} 個の項目", count == 1 ? "1 item" : $"{Count(count)} items");

    /// <summary>
    /// What is selected, for the status bar: the folders and files counted apart, and the total
    /// size of the files (a folder's size would take a long time to add up, so it is left out).
    /// "フォルダ 1 個・ファイル 2 個を選択　ファイルの合計 1.21 MB（1,268,416 バイト）"
    /// </summary>
    public static string Selection(int folders, int files, long fileBytes)
    {
        if (folders + files == 0) return "";
        string text;
        if (IsJapanese)
        {
            var parts = new List<string>();
            if (folders > 0) parts.Add($"フォルダ {Count(folders)} 個");
            if (files > 0) parts.Add($"ファイル {Count(files)} 個");
            text = string.Join("・", parts) + "を選択";
        }
        else
        {
            var parts = new List<string>();
            if (folders > 0) parts.Add(folders == 1 ? "1 folder" : $"{Count(folders)} folders");
            if (files > 0) parts.Add(files == 1 ? "1 file" : $"{Count(files)} files");
            text = string.Join(" and ", parts) + " selected";
        }
        if (files == 0) return text;
        string size = fileBytes < 1024 ? Bytes(fileBytes) : T($"{ShortSize(fileBytes)}（{Bytes(fileBytes)}）", $"{ShortSize(fileBytes)} ({Bytes(fileBytes)})");
        string total = folders > 0 ? T("ファイルの合計", "Files total") : T("合計", "Total");
        return text + Gap + T($"{total} {size}", $"{total}: {size}");
    }

    /// <summary>"2026/11/18  8:12" — the hour is padded with a space so columns line up.</summary>
    public static string Date(DateTime d) =>
        d.ToString("yyyy'/'MM'/'dd", CultureInfo.InvariantCulture) + " " +
        d.Hour.ToString(CultureInfo.InvariantCulture).PadLeft(2) + ":" +
        d.Minute.ToString("00", CultureInfo.InvariantCulture);
}
