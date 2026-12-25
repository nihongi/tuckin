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
            return Clipboard.ContainsFileDropList() || Clipboard.ContainsData(ShellItemList.Format);
        }
        catch (ExternalException)
        {
            return false;
        }
    }

    /// <summary>Items without paths on the clipboard (copied inside a zip folder), or null.</summary>
    public static ShellItemList? GetItems()
    {
        try
        {
            return Clipboard.GetDataObject() is { } data ? ShellItemList.From(data) : null;
        }
        catch (ExternalException)
        {
            return null;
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

/// <summary>
/// What is being dragged: files with paths (as Explorer drags ordinary files), or items without
/// paths such as files inside a zip folder.
/// </summary>
internal sealed class DropData
{
    private DropData(string[]? paths, ShellItemList? items)
    {
        Paths = paths;
        Items = items;
    }

    /// <summary>Files and folders with paths, or null.</summary>
    public string[]? Paths { get; }

    /// <summary>Items without paths (only when there are no <see cref="Paths"/>), or null.</summary>
    public ShellItemList? Items { get; }

    /// <summary>Whether <paramref name="path"/> is one of the dragged items.</summary>
    public bool Contains(string path) =>
        Paths != null && Paths.Any(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));

    public static DropData? From(IDataObject? data)
    {
        if (data == null) return null;
        if (DropRules.GetPaths(data) is { Length: > 0 } paths) return new DropData(paths, null);
        return ShellItemList.From(data) is { } items ? new DropData(null, items) : null;
    }
}

internal sealed class FilesDroppedEventArgs(DropData data, string targetFolder, FileOpKind kind) : EventArgs
{
    public DropData Data { get; } = data;
    public string TargetFolder { get; } = targetFolder;
    public FileOpKind Kind { get; } = kind;

    /// <summary>Set by the handler: the copy or move it started, so the drop can wait for it (see <see cref="DropCompletion"/>).</summary>
    public Task? Operation { get; set; }
}

/// <summary>
/// When a drop from another app is finished. TuckIn starts a copy or move and could return to the drag source at once,
/// but a source may clean up as soon as the drop returns: 7-Zip deletes the items it took out of an archive into a
/// temporary folder. So, as in File Explorer, a drop from another app is held until TuckIn's operation ends: on a
/// thread-pool thread when the source supports asynchronous drops (File Explorer does), so it is not kept waiting,
/// and otherwise in the drop itself, with TuckIn's windows still drawn meanwhile. TuckIn's own drags are not held.
/// </summary>
internal static class DropCompletion
{
    /// <summary>True while TuckIn itself is dragging.</summary>
    public static bool OwnDrag { get; private set; }

    private const int VK_ESCAPE = 0x1B;
    private const uint GA_ROOT = 2;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(Point pt);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);

    /// <summary>
    /// Starts a drag from TuckIn (returns when it is dropped). <paramref name="fromBehind"/>: TuckIn was left behind
    /// another app's window for the drag (see <see cref="LateActivation"/>).
    /// </summary>
    public static void DoOwnDrag(Control source, IDataObject data, DragDropEffects allowed, bool fromBehind)
    {
        void Continue(object? sender, QueryContinueDragEventArgs e)
        {
            // The keys go to the active window, which is another app's, so look at Esc here.
            if (e.EscapePressed || (GetAsyncKeyState(VK_ESCAPE) & 0x8000) != 0) e.Action = DragAction.Cancel;
            // Dropped in TuckIn itself: come forward (before a question about the copy or move can appear).
            else if (e.Action == DragAction.Drop && source.TopLevelControl is Form main &&
                     GetAncestor(WindowFromPoint(Control.MousePosition), GA_ROOT) == main.Handle) main.Activate();
        }

        OwnDrag = true;
        if (fromBehind) source.QueryContinueDrag += Continue;
        try
        {
            source.DoDragDrop(data, allowed);
        }
        finally
        {
            if (fromBehind) source.QueryContinueDrag -= Continue;
            OwnDrag = false;
        }
    }

    /// <summary>From OnDragDrop (the UI thread): returns to a source other than TuckIn only when <paramref name="operation"/> has ended.</summary>
    public static void WaitInDrop(Task? operation)
    {
        if (operation == null || OwnDrag) return;
        var ended = ((IAsyncResult)operation).AsyncWaitHandle;
        // The operation finishes on the UI thread (and Windows' dialogs belong to TuckIn's window), so keep it running.
        while (!operation.IsCompleted)
        {
            Application.DoEvents();
            ended.WaitOne(20);
        }
    }

    /// <summary>
    /// From IAsyncDropTarget.OnAsyncDragDrop (a thread-pool thread, for sources that support asynchronous drops):
    /// runs <paramref name="drop"/> on the UI thread, then waits here for the operation it started.
    /// </summary>
    public static void RunAsyncDrop(Control target, DragEventArgs e, Func<DragEventArgs, Task?> drop)
    {
        Task? operation = null;
        try
        {
            if (!target.IsDisposed) operation = target.Invoke(() => drop(e));
        }
        catch (ObjectDisposedException)
        {
            // The window closed meanwhile: nothing was started.
        }
        catch (InvalidOperationException)
        {
            // Its handle is gone (closing): nothing was started.
        }
        // TuckIn carries out the operation itself, so the drag source must not delete anything.
        e.Effect = DragDropEffects.None;
        ((IAsyncResult?)operation)?.AsyncWaitHandle.WaitOne();
    }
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
    /// The effect for dropping <paramref name="data"/> on <paramref name="target"/>. Items without
    /// paths (inside a zip folder) can only be copied out, as in Explorer.
    /// </summary>
    public static DragDropEffects Choose(DragEventArgs e, DropData data, string target)
    {
        if (data.Paths != null) return Choose(e, data.Paths, target);
        if (Network.IsServerPath(target)) return DragDropEffects.None;
        return (e.AllowedEffect & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy : DragDropEffects.None;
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
