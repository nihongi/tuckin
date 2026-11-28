using System.Globalization;
using System.Runtime.InteropServices;

namespace TuckIn;

/// <summary>The status bar's drive part: the total size, free space and use of the active window's drive.</summary>
internal sealed partial class MainForm
{
    private const int DriveRefreshMs = 5000;
    private const int DriveWarnPercent = 90; // like Explorer, the bar turns red from here

    private ToolStripStatusLabel? _driveText;
    private ToolStripProgressBar? _driveBar;
    private System.Windows.Forms.Timer? _driveTimer;
    private string? _driveFolder;   // the folder the drive part was last asked for
    private string? _driveQuerying; // the folder a query is running for

    private void AddDriveStatusItems(StatusStrip strip)
    {
        strip.ShowItemToolTips = true;
        _driveText = new ToolStripStatusLabel
        {
            Visible = false,
            BorderSides = ToolStripStatusLabelBorderSides.Left,
            BorderStyle = Border3DStyle.Etched,
        };
        _driveBar = new ToolStripProgressBar { Visible = false, AutoSize = false, Width = 60, Maximum = 100 };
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
        _driveText.Text = T(
            $"{s.Name}{gap}全容量 {Fmt.ShortSize(s.Total)}{gap}空き容量 {Fmt.ShortSize(s.Free)}{gap}使用率 {percent}%",
            $"{s.Name}{gap}Total {Fmt.ShortSize(s.Total)}{gap}Free {Fmt.ShortSize(s.Free)}{gap}{percent}% used");
        string tip = T(
            $"{s.Name}\n全容量: {Bytes(s.Total)} バイト\n使用中: {Bytes(used)} バイト\n空き容量: {Bytes(s.Free)} バイト",
            $"{s.Name}\nTotal: {Bytes(s.Total)} bytes\nUsed: {Bytes(used)} bytes\nFree: {Bytes(s.Free)} bytes");
        _driveText.ToolTipText = _driveBar.ToolTipText = tip;
        _driveBar.Value = percent;
        _driveText.Visible = _driveBar.Visible = true;
        // Red when the drive is nearly full, as File Explorer shows it.
        if (_driveBar.ProgressBar is { IsHandleCreated: true } bar)
            SendMessage(bar.Handle, PBM_SETSTATE, (IntPtr)(percent >= DriveWarnPercent ? PBST_ERROR : PBST_NORMAL), IntPtr.Zero);
    }

    private static string Bytes(long n) => n.ToString("#,0", CultureInfo.InvariantCulture);

    private const int PBM_SETSTATE = 0x0410, PBST_NORMAL = 1, PBST_ERROR = 2;

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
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
