using System.Globalization;
using System.Runtime.InteropServices;

namespace TuckIn;

/// <summary>The status bar's drive part: the total size, free space and use of the active window's drive.</summary>
internal sealed partial class MainForm
{
    // Moving to another folder or window, and TuckIn's own copies, moves and deletes, update it at once;
    // this only catches what other apps do, which can wait.
    private const int DriveRefreshMs = 30_000;
    private const int DriveWarnPercent = 90; // like Explorer, the bar turns red from here

    private ToolStripStatusLabel? _driveText;
    private DriveUsageBar? _driveBar;
    private System.Windows.Forms.Timer? _driveTimer;
    private string? _driveFolder;   // the folder the drive part was last asked for
    private string? _driveQuerying; // the folder a query is running for

    private readonly HashSet<char> _changedDrives = new();

    /// <summary>Windows says a drive (or a card in a reader) came or went: every folder window's tree follows.</summary>
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        var letters = DriveChanges.Letters(m);
        if (letters.Count == 0) return;
        // Answer Windows at once and do the work afterwards; one plug-in can bring several messages (one per volume).
        bool queued = _changedDrives.Count > 0;
        _changedDrives.UnionWith(letters);
        if (!queued && IsHandleCreated) BeginInvoke(ApplyDriveChanges);
    }

    private void ApplyDriveChanges()
    {
        if (IsDisposed || _changedDrives.Count == 0) return;
        var changed = _changedDrives.ToList();
        _changedDrives.Clear();
        foreach (char letter in changed) IconCache.Shared.ForgetDrive(letter);
        var drives = FolderTreeView.ReadDrives();
        foreach (var child in MdiChildren.OfType<ExplorerChildForm>()) child.UpdateDrives(drives, changed);
        UpdateDriveStatus(force: true);
    }

    private void AddDriveStatusItems(StatusStrip strip)
    {
        strip.ShowItemToolTips = true;
        _driveText = new ToolStripStatusLabel
        {
            Visible = false,
            BorderSides = ToolStripStatusLabelBorderSides.Left,
            BorderStyle = Border3DStyle.Etched,
        };
        // The size and margins of the progress bar it replaced.
        _driveBar = new DriveUsageBar
        {
            Visible = false,
            Size = new Size(60, LogicalToDeviceUnits(15)),
            Margin = new Padding(1, 3, 1, 3),
        };
        strip.Items.Add(_driveText);
        strip.Items.Add(_driveBar);
        _driveTimer = new System.Windows.Forms.Timer { Interval = DriveRefreshMs };
        _driveTimer.Tick += (_, _) => UpdateDriveStatus(force: true);
        _driveTimer.Start();
        FormClosed += (_, _) => _driveTimer.Dispose();
    }

    /// <summary>The folder whose drive is shown: the one the active window shows (or searched).</summary>
    private string? DriveFolder() => ActiveMdiChild switch
    {
        ExplorerChildForm child when child.CurrentPath.Length > 0 => child.CurrentPath,
        SearchResultForm results => results.Origin,
        _ => null,
    };

    /// <summary>
    /// Asks Windows for the space on the active window's drive, off the UI thread (a network drive can be slow
    /// to answer). Without <paramref name="force"/> it only asks when the folder has changed.
    /// </summary>
    private async void UpdateDriveStatus(bool force = false)
    {
        if (_driveText == null || _driveBar == null) return;
        string? folder = DriveFolder();
        if (folder == null)
        {
            _driveFolder = null;
            _driveText.Visible = _driveBar.Visible = false;
            return;
        }
        if (!force && folder == _driveFolder) return;
        _driveFolder = folder;
        if (_driveQuerying == folder) return;

        _driveQuerying = folder;
        DriveSpace? space;
        try
        {
            space = await Task.Run(() => DriveSpace.Query(folder));
        }
        finally
        {
            if (_driveQuerying == folder) _driveQuerying = null;
        }
        if (IsDisposed || _driveFolder != folder) return; // another folder was shown meanwhile; its own query shows it
        ShowDriveSpace(space);
    }

    private void ShowDriveSpace(DriveSpace? space)
    {
        if (_driveText == null || _driveBar == null) return;
        if (space is not { Total: > 0 } s)
        {
            _driveText.Visible = _driveBar.Visible = false;
            return;
        }
        long used = s.Total - s.Free;
        int percent = (int)Math.Clamp(used * 100 / s.Total, 0, 100); // cut off, so a nearly full drive is not "100%"
        string gap = Fmt.Gap;
        string text = T(
            $"{s.Name}{gap}全容量 {Fmt.ShortSize(s.Total)}{gap}空き容量 {Fmt.ShortSize(s.Free)}{gap}使用率 {percent}%",
            $"{s.Name}{gap}Total {Fmt.ShortSize(s.Total)}{gap}Free {Fmt.ShortSize(s.Free)}{gap}{percent}% used");
        if (_driveText.Text != text) _driveText.Text = text; // the status bar lays out again only when it changed
        string tip = T(
            $"{s.Name}\n全容量: {Bytes(s.Total)} バイト\n使用中: {Bytes(used)} バイト\n空き容量: {Bytes(s.Free)} バイト",
            $"{s.Name}\nTotal: {Bytes(s.Total)} bytes\nUsed: {Bytes(used)} bytes\nFree: {Bytes(s.Free)} bytes");
        _driveText.ToolTipText = _driveBar.ToolTipText = tip;
        _driveBar.Percent = percent;
        _driveBar.Warning = percent >= DriveWarnPercent; // red when the drive is nearly full, as File Explorer shows it
        _driveText.Visible = _driveBar.Visible = true;
    }

    private static string Bytes(long n) => n.ToString("#,0", CultureInfo.InvariantCulture);
}

/// <summary>The size and free space of the volume a folder is on (as the current user may use it).</summary>
internal sealed record DriveSpace(string Name, long Total, long Free)
{
    public static DriveSpace? Query(string folder)
    {
        try
        {
            if (!GetDiskFreeSpaceEx(folder, out ulong freeToCaller, out ulong total, out _)) return null;
            // The volume's own root, so a drive mounted in a folder is named by that folder.
            var buffer = new char[1024];
            string root = Path.GetPathRoot(folder) ?? folder;
            string name = GetVolumePathName(folder, buffer, buffer.Length)
                ? new string(buffer, 0, Array.IndexOf(buffer, '\0') is var end and >= 0 ? end : buffer.Length)
                : root;
            // On a drive made with subst, Windows names a folder below the root ("T:\Projects\"); a real
            // volume mounted in a folder is a reparse point, so anything else is taken as the drive's root.
            if (!IsSamePath(name, root) && (File.GetAttributes(name) & FileAttributes.ReparsePoint) == 0) name = root;
            name = name.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (name.Length == 0) name = folder;
            return new DriveSpace(name, (long)Math.Min(total, long.MaxValue), (long)Math.Min(freeToCaller, long.MaxValue));
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool IsSamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetDiskFreeSpaceExW")]
    private static extern bool GetDiskFreeSpaceEx(string directoryName, out ulong freeBytesAvailableToCaller,
        out ulong totalNumberOfBytes, out ulong totalNumberOfFreeBytes);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetVolumePathNameW")]
    private static extern bool GetVolumePathName(string fileName, [Out] char[] volumePathName, int bufferLength);
}
