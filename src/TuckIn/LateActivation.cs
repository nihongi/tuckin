using System.Runtime.InteropServices;

namespace TuckIn;

/// <summary>
/// Pressing the mouse button on something that can be dragged must not bring TuckIn in front of the window it is
/// to be dropped on. So, as in File Explorer, TuckIn stays behind when the button goes down, and comes forward when
/// the button is released without a drag. Only for a press while another app's window is the active one.
/// </summary>
internal sealed class LateActivation(Control control)
{
    public const int WM_MOUSEACTIVATE = 0x21;
    private const int WM_LBUTTONDOWN = 0x201;
    private const int HTCLIENT = 1;
    private const int MA_NOACTIVATE = 3;

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    /// <summary>True from a press that left TuckIn behind until the button is released or a drag starts.</summary>
    public bool Pending { get; private set; }

    /// <summary>
    /// Answers WM_MOUSEACTIVATE, which Windows sends before each press: returns true (the message is done) when the
    /// press is one that leaves TuckIn behind. <paramref name="canDrag"/> tells whether a drag can start at a point.
    /// </summary>
    public bool Handle(ref Message m, Func<Point, bool> canDrag)
    {
        long l = m.LParam.ToInt64();
        bool leftOnClient = (l & 0xFFFF) == HTCLIENT && ((l >> 16) & 0xFFFF) == WM_LBUTTONDOWN;
        if (!Press(leftOnClient && canDrag(control.PointToClient(Control.MousePosition)))) return false;
        m.Result = MA_NOACTIVATE;
        return true;
    }

    private bool Press(bool canDrag) =>
        Pending = canDrag && control.TopLevelControl is { } top && GetForegroundWindow() != top.Handle;

    private const int WH_CBT = 5;
    private const int HCBT_ACTIVATE = 5;
    private const int HCBT_SETFOCUS = 9;

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWindowsHookEx(int hook, HookProc proc, IntPtr module, uint threadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    /// <summary>
    /// Handles the press itself. Windows Forms and the tree control of Windows take the focus when the button goes
    /// down, which would bring TuckIn forward; while the press is pending, that is refused (for this control and its
    /// window only, so a message box that opens meanwhile works as always).
    /// </summary>
    public void HandlePress(Action press)
    {
        if (!Pending)
        {
            press();
            return;
        }
        IntPtr own = control.Handle, top = control.TopLevelControl?.Handle ?? IntPtr.Zero;
        HookProc refuse = (code, w, l) =>
            Pending && ((code == HCBT_SETFOCUS && w == own) || (code == HCBT_ACTIVATE && w == top)) ? 1 : CallNextHookEx(IntPtr.Zero, code, w, l);
        var hook = SetWindowsHookEx(WH_CBT, refuse, IntPtr.Zero, GetCurrentThreadId());
        try
        {
            press();
        }
        finally
        {
            if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
            GC.KeepAlive(refuse);
        }
    }

    /// <summary>A drag starts: TuckIn stays behind. Returns whether it was behind.</summary>
    public bool DragStarts()
    {
        bool pending = Pending;
        Pending = false;
        return pending;
    }

    /// <summary>The button was released without a drag: does now what the press would have done.</summary>
    public void Released()
    {
        if (!Pending) return;
        Pending = false;
        if (control.FindForm() is { IsMdiChild: true } child) child.Activate();
        (control.TopLevelControl as Form)?.Activate();
        control.Focus();
    }
}
