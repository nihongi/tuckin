using System.Collections.Specialized;
using System.Runtime.InteropServices;

namespace TuckIn;

/// <summary>
/// Files on the clipboard in the same format Explorer uses (CF_HDROP + "Preferred DropEffect"),
/// so copy / cut / paste work in both directions between TuckIn and Explorer.
/// </summary>
internal static class FileClipboard
{
    private const string PreferredDropEffect = "Preferred DropEffect";
    private const int DropEffectCopy = 1;
    private const int DropEffectMove = 2;
    private const int DropEffectLink = 4;

    public static bool Set(IReadOnlyList<string> paths, bool cut)
    {
        var list = new StringCollection();
        list.AddRange(paths.ToArray());
        var data = new DataObject();
        data.SetFileDropList(list);
        // Explorer writes COPY|LINK for copy and MOVE for cut.
        int effect = cut ? DropEffectMove : DropEffectCopy | DropEffectLink;
        data.SetData(PreferredDropEffect, new MemoryStream(BitConverter.GetBytes(effect)));
        try
        {
            Clipboard.SetDataObject(data, true, 5, 100);
            return true;
        }
        catch (ExternalException)
        {
            return false;
        }
    }

    public static bool HasFiles()
    {
        try
        {
            return Clipboard.ContainsFileDropList();
        }
        catch (ExternalException)
        {
            return false;
        }
    }

    /// <summary>The files on the clipboard and whether they were cut, or null when there are none.</summary>
    public static (string[] Paths, bool Cut)? Get()
    {
        try
        {
            if (Clipboard.GetDataObject() is not { } data || !data.GetDataPresent(DataFormats.FileDrop)) return null;
            if (data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } paths) return null;
            bool cut = false;
            if (data.GetDataPresent(PreferredDropEffect) && data.GetData(PreferredDropEffect) is MemoryStream ms && ms.Length >= 4)
            {
                var bytes = new byte[4];
                ms.Position = 0;
                ms.ReadExactly(bytes);
                int effect = BitConverter.ToInt32(bytes);
                cut = (effect & DropEffectMove) != 0 && (effect & DropEffectCopy) == 0;
            }
            return (paths, cut);
        }
        catch (ExternalException)
        {
            return null;
        }
    }

    public static void Clear()
    {
        try
        {
            Clipboard.Clear();
        }
        catch (ExternalException)
        {
            // Busy clipboard: leaving the old entry is harmless (pasting again moves nothing).
        }
    }
}

internal sealed class FilesDroppedEventArgs(string[] paths, string targetFolder, FileOpKind kind) : EventArgs
{
    public string[] Paths { get; } = paths;
    public string TargetFolder { get; } = targetFolder;
    public FileOpKind Kind { get; } = kind;
}

internal sealed class RenameRequestedEventArgs(string path, string newName) : EventArgs
{
    public string Path { get; } = path;
    public string NewName { get; } = newName;
}

/// <summary>Decides what a file drop means, following Explorer's rules.</summary>
internal static class DropRules
{
    private const int KeyShift = 4;
    private const int KeyCtrl = 8;

    public static string[]? GetPaths(IDataObject? data)
    {
        try
        {
            return data != null && data.GetDataPresent(DataFormats.FileDrop) ? data.GetData(DataFormats.FileDrop) as string[] : null;
        }
        catch (ExternalException)
        {
            return null;
        }
    }

    /// <summary>
    /// Ctrl = copy, Shift = move; otherwise move on the same drive and copy to another drive.
    /// Returns None for drops that would do nothing or are impossible (a folder into itself).
    /// </summary>
    public static DragDropEffects Choose(DragEventArgs e, IReadOnlyList<string> sources, string target)
    {
        if (sources.Count == 0) return DragDropEffects.None;
        // A computer is not a folder: nothing can be put there.
        if (Network.IsServerPath(target)) return DragDropEffects.None;
        if (sources.Any(s => PathUtil.IsSameOrUnder(target, s))) return DragDropEffects.None;
        // A whole share (or computer) can be copied from, never moved away.
        if (sources.Any(s => Network.IsShareRoot(s) || Network.IsServerPath(s)))
            return (e.AllowedEffect & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy : DragDropEffects.None;

        bool ctrl = (e.KeyState & KeyCtrl) != 0;
        bool shift = (e.KeyState & KeyShift) != 0;
        DragDropEffects wanted;
        if (ctrl && !shift) wanted = DragDropEffects.Copy;
        else if (shift && !ctrl) wanted = DragDropEffects.Move;
        else wanted = PathUtil.SameVolume(sources[0], target) ? DragDropEffects.Move : DragDropEffects.Copy;

        if (wanted == DragDropEffects.Move && sources.All(s => PathUtil.SamePath(Path.GetDirectoryName(s), target)))
            return DragDropEffects.None;
        if ((e.AllowedEffect & wanted) != 0) return wanted;
        return (e.AllowedEffect & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy : DragDropEffects.None;
    }

    public static FileOpKind ToKind(DragDropEffects effect) =>
        effect == DragDropEffects.Move ? FileOpKind.Move : FileOpKind.Copy;
}
