using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace TuckIn;

/// <summary>Windows' WM_DEVICECHANGE messages about drives: a drive (or a card in a reader) coming or going.</summary>
internal static class DriveChanges
{
    public const int WM_DEVICECHANGE = 0x0219;
    public const int DBT_DEVICEARRIVAL = 0x8000;
    public const int DBT_DEVICEQUERYREMOVE = 0x8001;
    public const int DBT_DEVICEQUERYREMOVEFAILED = 0x8002;
    public const int DBT_DEVICEREMOVEPENDING = 0x8003;
    public const int DBT_DEVICEREMOVECOMPLETE = 0x8004;
    public const int DBT_DEVTYP_VOLUME = 2;
    public const int DBT_DEVTYP_HANDLE = 6;

    // DEV_BROADCAST_HDR: dbch_size, dbch_devicetype, dbch_reserved; DEV_BROADCAST_VOLUME adds dbcv_unitmask, dbcv_flags.
    private const int DevTypeOffset = 4;
    private const int UnitMaskOffset = 12;

    /// <summary>
    /// The drive letters (upper case) a WM_DEVICECHANGE message says have come or gone, or an empty list
    /// when it is about something else. Windows sends these to every top-level window.
    /// </summary>
    public static IReadOnlyList<char> Letters(Message m)
    {
        if (m.Msg != WM_DEVICECHANGE || m.LParam == IntPtr.Zero) return [];
        int kind = (int)m.WParam;
        if (kind != DBT_DEVICEARRIVAL && kind != DBT_DEVICEREMOVECOMPLETE) return [];
        if (Marshal.ReadInt32(m.LParam, DevTypeOffset) != DBT_DEVTYP_VOLUME) return [];
        return LettersOf((uint)Marshal.ReadInt32(m.LParam, UnitMaskOffset));
    }

    /// <summary>The letters of a unit mask: bit 0 is A, bit 1 is B, and so on.</summary>
    public static IReadOnlyList<char> LettersOf(uint mask)
    {
        var letters = new List<char>();
        for (int i = 0; i < 26; i++)
        {
            if ((mask & (1u << i)) != 0) letters.Add((char)('A' + i));
        }
        return letters;
    }

    /// <summary>The upper-case drive letter of a path such as E:\Photos, or null (a network path, for example).</summary>
    public static char? LetterOf(string path) =>
        path.Length >= 2 && path[1] == ':' && char.IsAsciiLetter(path[0]) ? char.ToUpperInvariant(path[0]) : null;
}

/// <summary>
/// Lets Windows remove a drive ("Safely Remove Hardware", or Eject) while a folder window shows a folder on it.
/// The window watches its folder for changes, which keeps the folder open, and an open folder makes Windows
/// say the drive is in use. This asks Windows to say first when the drive is about to be removed, so the
/// window can stop watching; if the removal is called off, the window watches again.
/// </summary>
internal sealed class RemovalGuard : NativeWindow, IDisposable
{
    private static readonly IntPtr HWND_MESSAGE = new(-3);
    private const uint FILE_LIST_DIRECTORY = 0x1;
    private const uint FILE_SHARE_ALL = 0x1 | 0x2 | 0x4; // read, write, delete
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000; // needed to open a folder
    private const uint DEVICE_NOTIFY_WINDOW_HANDLE = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct DEV_BROADCAST_HANDLE
    {
        public int dbch_size;
        public int dbch_devicetype;
        public int dbch_reserved;
        public IntPtr dbch_handle;
        public IntPtr dbch_hdevnotify;
        public Guid dbch_eventguid;
        public int dbch_nameoffset;
        public byte dbch_data;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr RegisterDeviceNotification(IntPtr recipient, ref DEV_BROADCAST_HANDLE filter, uint flags);

    [DllImport("user32.dll")]
    private static extern bool UnregisterDeviceNotification(IntPtr handle);

    private SafeFileHandle? _folder; // only held so Windows knows which drive to tell about
    private IntPtr _notify;

    /// <summary>Windows asks whether the drive may be removed: stop watching the folder now.</summary>
    public event EventHandler? RemovalRequested;

    /// <summary>The removal was called off (something else kept the drive in use): the folder can be watched again.</summary>
    public event EventHandler? RemovalCancelled;

    public RemovalGuard()
    {
        // A message-only window: it gets the messages asked for here and no broadcasts.
        CreateHandle(new CreateParams { Parent = HWND_MESSAGE });
    }

    /// <summary>True while Windows will say before the drive of the watched folder is removed.</summary>
    public bool Watching => _notify != IntPtr.Zero;

    /// <summary>Asks to be told before the drive of <paramref name="folder"/> is removed; null stops.</summary>
    public void Watch(string? folder)
    {
        Stop();
        if (folder == null || Handle == IntPtr.Zero || DriveChanges.LetterOf(folder) == null) return;
        var handle = CreateFile(PathUtil.ForIo(folder), FILE_LIST_DIRECTORY, FILE_SHARE_ALL, IntPtr.Zero,
            OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            handle.Dispose();
            return;
        }
        var filter = new DEV_BROADCAST_HANDLE
        {
            dbch_size = Marshal.SizeOf<DEV_BROADCAST_HANDLE>(),
            dbch_devicetype = DriveChanges.DBT_DEVTYP_HANDLE,
            dbch_handle = handle.DangerousGetHandle(),
        };
        _notify = RegisterDeviceNotification(Handle, ref filter, DEVICE_NOTIFY_WINDOW_HANDLE);
        if (_notify == IntPtr.Zero)
        {
            // Some drives (network drives, for example) cannot tell; then nothing is kept open here either.
            handle.Dispose();
            return;
        }
        _folder = handle;
    }

    public void Stop()
    {
        CloseFolder();
        if (_notify != IntPtr.Zero)
        {
            UnregisterDeviceNotification(_notify);
            _notify = IntPtr.Zero;
        }
    }

    private void CloseFolder()
    {
        _folder?.Dispose();
        _folder = null;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == DriveChanges.WM_DEVICECHANGE && m.LParam != IntPtr.Zero && _notify != IntPtr.Zero &&
            Marshal.ReadInt32(m.LParam, 4) == DriveChanges.DBT_DEVTYP_HANDLE &&
            Marshal.PtrToStructure<DEV_BROADCAST_HANDLE>(m.LParam).dbch_hdevnotify == _notify)
        {
            switch ((int)m.WParam)
            {
                case DriveChanges.DBT_DEVICEQUERYREMOVE:
                    // Keep the notification, so a removal that is called off is heard of too.
                    CloseFolder();
                    RemovalRequested?.Invoke(this, EventArgs.Empty);
                    m.Result = new IntPtr(1); // TRUE: TuckIn does not stop the removal
                    return;
                case DriveChanges.DBT_DEVICEQUERYREMOVEFAILED:
                    Stop();
                    RemovalCancelled?.Invoke(this, EventArgs.Empty);
                    m.Result = new IntPtr(1);
                    return;
                case DriveChanges.DBT_DEVICEREMOVEPENDING:
                case DriveChanges.DBT_DEVICEREMOVECOMPLETE:
                    Stop();
                    m.Result = new IntPtr(1);
                    return;
            }
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        Stop();
        DestroyHandle();
    }
}
