using System.Runtime.InteropServices;

namespace TuckIn;

internal enum OperationKind
{
    Copy,
    Move,
    Recycle,
    Delete,
}

internal enum OperationState
{
    /// <summary>Working, and the progress keeps moving.</summary>
    Running,

    /// <summary>Probably waiting for the user: a Windows confirmation is open, or progress has stopped.</summary>
    Waiting,

    Completed,
    Cancelled,
    Failed,
}

/// <summary>
/// A copy, move or delete that Windows is carrying out for TuckIn. The progress comes from
/// Windows' copy engine (see <see cref="ProgressSink"/>); everything else in this class runs on
/// the UI thread, and <see cref="Changed"/> is raised there.
/// </summary>
internal sealed class RunningOperation
{
    /// <summary>No progress for this long (after it started moving) means Windows is probably waiting for an answer.</summary>
    private const int StallMilliseconds = 5000;

    private readonly SynchronizationContext _ui;
    private int _postedPercent = -1;
    private long _lastProgressTick;

    public RunningOperation(OperationKind kind, int count, IEnumerable<string> folders, string? destination)
    {
        _ui = SynchronizationContext.Current ?? throw new InvalidOperationException("Create on the UI thread.");
        Kind = kind;
        Count = count;
        Destination = destination;
        Folders = folders.Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _lastProgressTick = Environment.TickCount64;
        _progressWindowsBefore = OperationWindows.ProgressWindows();
    }

    /// <summary>Windows' progress windows of earlier operations still shown when this one started.</summary>
    private readonly HashSet<IntPtr> _progressWindowsBefore;

    public OperationKind Kind { get; }
    public int Count { get; }
    public string? Destination { get; }

    /// <summary>The folders whose windows should show this operation (sources and destination).</summary>
    public IReadOnlyList<string> Folders { get; }

    /// <summary>0–100, or -1 before Windows has reported any progress.</summary>
    public int Percent { get; private set; } = -1;

    public OperationState State { get; private set; } = OperationState.Running;

    public bool IsActive => State is OperationState.Running or OperationState.Waiting;

    /// <summary>The Win32 id of the thread that runs the operation (and owns Windows' dialogs for it).</summary>
    public uint OsThreadId { get; set; }

    public event EventHandler? Changed;

    public bool Involves(string folder) => Folders.Any(f => PathUtil.SamePath(f, folder));

    // ---- texts ---------------------------------------------------------------------------

    private string Doing => Kind switch
    {
        OperationKind.Copy => T("コピー中", "Copying"),
        OperationKind.Move => T("移動中", "Moving"),
        OperationKind.Recycle => T("ごみ箱に移動中", "Moving to the Recycle Bin"),
        _ => T("完全に削除中", "Deleting permanently"),
    };

    private string Done => Kind switch
    {
        OperationKind.Copy => T("コピーしました", "Copied"),
        OperationKind.Move => T("移動しました", "Moved"),
        OperationKind.Recycle => T("ごみ箱に移動しました", "Moved to the Recycle Bin"),
        _ => T("完全に削除しました", "Deleted permanently"),
    };

    private string Noun => Kind switch
    {
        OperationKind.Copy => T("コピー", "Copy"),
        OperationKind.Move => T("移動", "Move"),
        OperationKind.Recycle => T("ごみ箱への移動", "Moving to the Recycle Bin"),
        _ => T("削除", "Delete"),
    };

    /// <summary>Short form for a window title, such as "移動中 20%"; empty once finished.</summary>
    public string TitleSuffix => State switch
    {
        OperationState.Running => Percent >= 0 ? $"{Doing} {Percent}%" : Doing,
        OperationState.Waiting => T($"{Noun}が止まっています", $"{Noun} paused"),
        _ => "",
    };

    /// <summary>The line shown in the banner of a folder window.</summary>
    public string Description
    {
        get
        {
            string what = T($"{Count:#,0} 個", Count == 1 ? "1 item" : $"{Count:#,0} items");
            if (Destination != null && Kind is OperationKind.Copy or OperationKind.Move) what += $" → {Destination}";
            string gap = Fmt.Gap;
            string percent = Percent >= 0 ? $"{Percent}%" : T("開始前", "not started");
            return State switch
            {
                OperationState.Running => $"{(Percent >= 0 ? $"{Doing} {Percent}%" : $"{Doing}…")}{gap}{what}",
                OperationState.Waiting => T($"{Noun}が止まっています({percent})。Windows の確認の画面が出ていないか確かめてください",
                    $"{Noun} paused ({percent}). Look for a Windows window asking a question") + gap + what,
                OperationState.Completed => $"{Done}{gap}{what}",
                OperationState.Cancelled => DoneCount switch
                {
                    0 => T($"{Noun}を取りやめました", $"{Noun} canceled"),
                    > 0 => T($"{Noun}を中止しました({DoneCount:#,0} 個は済んでいます)",
                        $"{Noun} stopped ({(DoneCount == 1 ? "1 item" : $"{DoneCount:#,0} items")} done)"),
                    _ => T($"{Noun}を中止しました(一部だけ済んでいる場合があります)", $"{Noun} stopped (some items may be done)"),
                } + gap + what,
                _ => T($"{Noun}できませんでした", $"{Noun} failed") + gap + what,
            };
        }
    }

    // ---- progress --------------------------------------------------------------------------

    /// <summary>Called by the progress sink on the operation's thread.</summary>
    internal void ReportFromWorker(uint total, uint soFar)
    {
        int percent = total == 0 ? 0 : (int)Math.Min(100, (ulong)soFar * 100 / total);
        if (Interlocked.Exchange(ref _postedPercent, percent) == percent) return;
        _ui.Post(_ => ApplyProgress(percent), null);
    }

    private void ApplyProgress(int percent)
    {
        if (!IsActive) return;
        _lastProgressTick = Environment.TickCount64;
        Percent = percent;
        State = OperationState.Running;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Called every second on the UI thread: notices when Windows is waiting for an answer.</summary>
    public void CheckWaiting()
    {
        if (!IsActive) return;
        var (dialog, progressWindow) = OperationWindows.Inspect(OsThreadId, _progressWindowsBefore);
        bool stalled = Percent >= 0 && Percent < 100 && Environment.TickCount64 - _lastProgressTick > StallMilliseconds;
        var state = dialog || stalled ? OperationState.Waiting : OperationState.Running;
        bool shown = WindowsShown || dialog || progressWindow || state == OperationState.Waiting;
        if (state == State && shown == WindowsShown) return;
        State = state;
        WindowsShown = shown;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Windows has shown its progress window or a question for this operation (it does so only when the
    /// operation takes a while, or needs an answer). Stays true once set.
    /// </summary>
    public bool WindowsShown { get; private set; }

    /// <summary>How many items were done when it was cancelled, when that is known (deleting); otherwise null.</summary>
    public int? DoneCount { get; private set; }

    public void Finish(OperationState state, int? doneCount = null)
    {
        State = state;
        DoneCount = doneCount;
        if (state == OperationState.Completed) Percent = 100;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Brings Windows' progress or confirmation window for this operation to the front.</summary>
    public void BringWindowsDialogToFront() => OperationWindows.BringToFront(OsThreadId, _progressWindowsBefore);
}

/// <summary>
/// Finds the windows that Windows' copy engine opened for an operation: its questions on the operation's
/// thread, and its progress window, which Windows runs on a thread of its own in TuckIn's process.
/// </summary>
internal static class OperationWindows
{
    private delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumThreadWindows(uint threadId, EnumProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int cmd);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder name, int max);

    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentThreadId();

    private const int SW_RESTORE = 9;
    private const string ProgressClass = "OperationStatusWindow";

    private static List<(IntPtr Handle, string Class)> Windows(uint threadId)
    {
        var list = new List<(IntPtr, string)>();
        if (threadId == 0) return list;
        EnumThreadWindows(threadId, (h, _) =>
        {
            if (IsWindowVisible(h))
            {
                var name = new System.Text.StringBuilder(64);
                GetClassName(h, name, name.Capacity);
                list.Add((h, name.ToString()));
            }
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// <summary>Windows' progress windows shown in TuckIn's process (on whichever threads Windows runs them).</summary>
    public static HashSet<IntPtr> ProgressWindows()
    {
        var found = new HashSet<IntPtr>();
        uint me = (uint)Environment.ProcessId;
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out uint pid);
            if (pid == me && IsWindowVisible(h))
            {
                var name = new System.Text.StringBuilder(64);
                GetClassName(h, name, name.Capacity);
                if (name.ToString() == ProgressClass) found.Add(h);
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>
    /// Whether a confirmation dialog (such as "完全に削除しますか?") waits on that thread, and whether
    /// Windows has shown a progress window that was not there before (<paramref name="before"/>). Windows
    /// opens one for each operation that takes more than a moment (about a second), on a thread of its
    /// own, and keeps the last one up for a moment after the operation ends; so only a new one counts.
    /// </summary>
    public static (bool Dialog, bool ProgressWindow) Inspect(uint threadId, HashSet<IntPtr> before) =>
        (Windows(threadId).Any(w => w.Class == "#32770"), ProgressWindows().Any(h => !before.Contains(h)));

    public static void BringToFront(uint threadId, HashSet<IntPtr> before)
    {
        var windows = Windows(threadId);
        var target = windows.FirstOrDefault(w => w.Class == "#32770");
        if (target.Handle == IntPtr.Zero)
        {
            var progress = ProgressWindows();
            target = (progress.FirstOrDefault(h => !before.Contains(h)), ProgressClass);
            if (target.Handle == IntPtr.Zero) target = (progress.FirstOrDefault(), ProgressClass);
        }
        if (target.Handle == IntPtr.Zero && windows.Count > 0) target = windows[0];
        if (target.Handle == IntPtr.Zero) return;
        if (IsIconic(target.Handle)) ShowWindow(target.Handle, SW_RESTORE);
        SetForegroundWindow(target.Handle);
    }
}

/// <summary>Receives progress from IFileOperation and hands it to a <see cref="RunningOperation"/>.</summary>
[ComVisible(true)]
[ClassInterface(ClassInterfaceType.None)]
public sealed class ProgressSink : IFileOperationProgressSink
{
    private readonly RunningOperation _operation;

    internal ProgressSink(RunningOperation operation) => _operation = operation;

    public int StartOperations() => 0;
    public int FinishOperations(int hrResult) => 0;
    public int PreRenameItem(uint dwFlags, IntPtr psiItem, string? pszNewName) => 0;
    public int PostRenameItem(uint dwFlags, IntPtr psiItem, string? pszNewName, int hrRename, IntPtr psiNewlyCreated) => 0;
    public int PreMoveItem(uint dwFlags, IntPtr psiItem, IntPtr psiDestinationFolder, string? pszNewName) => 0;
    public int PostMoveItem(uint dwFlags, IntPtr psiItem, IntPtr psiDestinationFolder, string? pszNewName, int hrMove, IntPtr psiNewlyCreated) => 0;
    public int PreCopyItem(uint dwFlags, IntPtr psiItem, IntPtr psiDestinationFolder, string? pszNewName) => 0;
    public int PostCopyItem(uint dwFlags, IntPtr psiItem, IntPtr psiDestinationFolder, string? pszNewName, int hrCopy, IntPtr psiNewlyCreated) => 0;
    public int PreDeleteItem(uint dwFlags, IntPtr psiItem) => 0;
    public int PostDeleteItem(uint dwFlags, IntPtr psiItem, int hrDelete, IntPtr psiNewlyCreated) => 0;
    public int PreNewItem(uint dwFlags, IntPtr psiDestinationFolder, string? pszNewName) => 0;
    public int PostNewItem(uint dwFlags, IntPtr psiDestinationFolder, string? pszNewName, string? pszTemplateName, uint dwFileAttributes, int hrNew, IntPtr psiNewItem) => 0;

    public int UpdateProgress(uint iWorkTotal, uint iWorkSoFar)
    {
        _operation.ReportFromWorker(iWorkTotal, iWorkSoFar);
        return 0;
    }

    public int ResetTimer() => 0;
    public int PauseTimer() => 0;
    public int ResumeTimer() => 0;
}

/// <summary>IFileOperationProgressSink. Shell items are passed as raw pointers: they are only borrowed.</summary>
[ComImport]
[Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IFileOperationProgressSink
{
    [PreserveSig] int StartOperations();
    [PreserveSig] int FinishOperations(int hrResult);
    [PreserveSig] int PreRenameItem(uint dwFlags, IntPtr psiItem, [MarshalAs(UnmanagedType.LPWStr)] string? pszNewName);
    [PreserveSig] int PostRenameItem(uint dwFlags, IntPtr psiItem, [MarshalAs(UnmanagedType.LPWStr)] string? pszNewName, int hrRename, IntPtr psiNewlyCreated);
    [PreserveSig] int PreMoveItem(uint dwFlags, IntPtr psiItem, IntPtr psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string? pszNewName);
    [PreserveSig] int PostMoveItem(uint dwFlags, IntPtr psiItem, IntPtr psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string? pszNewName, int hrMove, IntPtr psiNewlyCreated);
    [PreserveSig] int PreCopyItem(uint dwFlags, IntPtr psiItem, IntPtr psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string? pszNewName);
    [PreserveSig] int PostCopyItem(uint dwFlags, IntPtr psiItem, IntPtr psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string? pszNewName, int hrCopy, IntPtr psiNewlyCreated);
    [PreserveSig] int PreDeleteItem(uint dwFlags, IntPtr psiItem);
    [PreserveSig] int PostDeleteItem(uint dwFlags, IntPtr psiItem, int hrDelete, IntPtr psiNewlyCreated);
    [PreserveSig] int PreNewItem(uint dwFlags, IntPtr psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string? pszNewName);
    [PreserveSig] int PostNewItem(uint dwFlags, IntPtr psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string? pszNewName, [MarshalAs(UnmanagedType.LPWStr)] string? pszTemplateName, uint dwFileAttributes, int hrNew, IntPtr psiNewItem);
    [PreserveSig] int UpdateProgress(uint iWorkTotal, uint iWorkSoFar);
    [PreserveSig] int ResetTimer();
    [PreserveSig] int PauseTimer();
    [PreserveSig] int ResumeTimer();
}
