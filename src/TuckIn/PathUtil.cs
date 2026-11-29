namespace TuckIn;

internal static class PathUtil
{
    private const string ExtendedPrefix = @"\\?\";
    private const string ExtendedUncPrefix = @"\\?\UNC\";

    public static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>
    /// Makes a path absolute without dropping a trailing "." or space from a folder name, which
    /// Path.GetFullPath does ("trailing." would become "trailing", a different folder).
    /// </summary>
    public static string ToFullPath(string path)
    {
        if (!Path.IsPathFullyQualified(path)) path = Path.GetFullPath(path);
        return Path.TrimEndingDirectorySeparator(path);
    }

    /// <summary>True when a part of the path ends with "." or a space, which Windows normally strips.</summary>
    private static bool NeedsExtendedPath(string path) =>
        path.Split('\\', StringSplitOptions.RemoveEmptyEntries).Any(s => s != "." && s != ".." && (s.EndsWith('.') || s.EndsWith(' ')));

    /// <summary>
    /// The form of <paramref name="path"/> to hand to file system calls: with the \\?\ prefix when
    /// a folder name ends with "." or a space, so Windows takes the name as it is.
    /// </summary>
    public static string ForIo(string path)
    {
        if (path.StartsWith(ExtendedPrefix, StringComparison.Ordinal) || !NeedsExtendedPath(path)) return path;
        return path.StartsWith(@"\\", StringComparison.Ordinal) ? ExtendedUncPrefix + path[2..] : ExtendedPrefix + path;
    }

    /// <summary>Removes the \\?\ prefix that <see cref="ForIo"/> may have added, for showing and storing paths.</summary>
    public static string FromIo(string path)
    {
        if (path.StartsWith(ExtendedUncPrefix, StringComparison.OrdinalIgnoreCase)) return @"\\" + path[ExtendedUncPrefix.Length..];
        if (path.StartsWith(ExtendedPrefix, StringComparison.Ordinal)) return path[ExtendedPrefix.Length..];
        return path;
    }

    /// <summary>
    /// The folder that contains <paramref name="path"/>, worked out from the text (no normalizing).
    /// The top of a network share (\\NAME\SHARE) is inside its computer (\\NAME), whose list of shares TuckIn shows.
    /// </summary>
    public static string? ParentOf(string path)
    {
        string trimmed = Path.TrimEndingDirectorySeparator(path);
        if (Network.IsShareRoot(trimmed)) return Network.ServerOf(trimmed);
        if (Network.IsServerPath(trimmed)) return null;
        return Path.GetDirectoryName(trimmed);
    }

    /// <summary>
    /// The last part of a path: the folder or file name, or the share name of \\NAME\SHARE and the computer
    /// name of \\NAME (for which Path.GetFileName gives nothing, as they are roots).
    /// </summary>
    public static string LastName(string path)
    {
        string trimmed = path.TrimEnd('\\');
        int slash = trimmed.LastIndexOf('\\');
        return slash < 0 ? trimmed : trimmed[(slash + 1)..];
    }

    /// <summary>
    /// <paramref name="path"/> shortened to <paramref name="maxWidth"/> (as measured by <paramref name="measure"/>)
    /// by putting "..." for folders in the middle: the root (C:\ or \\NAME\SHARE) and as many of the last folders
    /// as fit stay, as in "C:\Users\...\Project\Docs". The root and the last folder are kept even if they do not fit.
    /// </summary>
    public static string Compact(string path, Func<string, int> measure, int maxWidth)
    {
        if (measure(path) <= maxWidth) return path;
        string root = Path.GetPathRoot(path) ?? "";
        if (root.Length == 0) return path;
        string[] parts = path[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return path;
        string head = root.TrimEnd('\\') + "\\...\\";
        int keep = parts.Length - 1;
        while (keep > 1 && measure(head + string.Join('\\', parts[^keep..])) > maxWidth) keep--;
        return head + string.Join('\\', parts[^keep..]);
    }

    /// <summary>\\NAME without a trailing separator (Path.TrimEndingDirectorySeparator keeps it on roots).</summary>
    public static string TrimServer(string path) => Network.IsServerPath(path) ? path.TrimEnd('\\') : path;

    public static bool SamePath(string? a, string? b)
    {
        if (a == null || b == null) return false;
        try
        {
            return string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>True when <paramref name="path"/> is <paramref name="root"/> or inside it.</summary>
    public static bool IsSameOrUnder(string path, string root)
    {
        path = Path.TrimEndingDirectorySeparator(path);
        root = Path.TrimEndingDirectorySeparator(root);
        if (string.Equals(path, root, StringComparison.OrdinalIgnoreCase)) return true;
        string prefix = root.EndsWith('\\') ? root : root + "\\";
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when both paths are on the same drive or share, where a move is just a rename.</summary>
    public static bool SameVolume(string a, string b) =>
        string.Equals(Path.GetPathRoot(a), Path.GetPathRoot(b), StringComparison.OrdinalIgnoreCase);
}
