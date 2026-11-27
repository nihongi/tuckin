using System.Runtime.InteropServices;

namespace TuckIn;

/// <summary>
/// The progress bar on TuckIn's taskbar button (like Explorer's while copying), and flashing the
/// button to say an operation has finished. Use from the UI thread.
/// </summary>
internal static class TaskbarProgress
{
    public enum State
    {
        None = 0,
        Indeterminate = 0x1,
        Normal = 0x2,
        Error = 0x4,
        Paused = 0x8,
    }

    private static ITaskbarList3? _taskbar;
    private static bool _unavailable;

    private static ITaskbarList3? Taskbar
    {
        get
        {
            if (_taskbar != null || _unavailable) return _taskbar;
            try
            {
                var list = (ITaskbarList3)new TaskbarListComObject();
                list.HrInit();
                _taskbar = list;
            }
            catch (Exception)
            {
                _unavailable = true; // no taskbar (for example, Explorer is not running)
            }
            return _taskbar;
        }
    }

    public static void Set(IntPtr window, State state, int percent = 0)
    {
        if (Taskbar is not { } taskbar) return;
        try
        {
            taskbar.SetProgressState(window, (int)state);
            if (state is State.Normal or State.Paused or State.Error)
                taskbar.SetProgressValue(window, (ulong)Math.Clamp(percent, 0, 100), 100);
        }
        catch (Exception)
        {
            // The taskbar button may not exist yet; the next update tries again.
        }
    }

    /// <summary>Flashes the taskbar button until the window is activated (only when it is in the background).</summary>
    public static void Flash(IntPtr window)
    {
        var info = new FLASHWINFO
        {
            cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
            hwnd = window,
            dwFlags = FLASHW_TRAY | FLASHW_TIMERNOFG,
        };
        FlashWindowEx(ref info);
    }

    private const uint FLASHW_TRAY = 0x2;
    private const uint FLASHW_TIMERNOFG = 0xC;

    [StructLayout(LayoutKind.Sequential)]
    private struct FLASHWINFO
    {
        public uint cbSize;
        public IntPtr hwnd;
        public uint dwFlags;
        public uint uCount;
        public uint dwTimeout;
    }

    [DllImport("user32.dll")]
    private static extern bool FlashWindowEx(ref FLASHWINFO info);

    [ComImport]
    [Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
    private class TaskbarListComObject
    {
    }

    [ComImport]
    [Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList3
    {
        // ITaskbarList
        void HrInit();
        void AddTab(IntPtr hwnd);
        void DeleteTab(IntPtr hwnd);
        void ActivateTab(IntPtr hwnd);
        void SetActiveAlt(IntPtr hwnd);
        // ITaskbarList2
        void MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
        // ITaskbarList3 (only the methods used here; later ones are not declared)
        void SetProgressValue(IntPtr hwnd, ulong completed, ulong total);
        void SetProgressState(IntPtr hwnd, int flags);
    }
}
