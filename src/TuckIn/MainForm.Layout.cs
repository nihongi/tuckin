using System.Media;

namespace TuckIn;

/// <summary>
/// 常に手前に表示, the main window's default position, and 配置 (folder windows saved by name).
/// </summary>
internal sealed partial class MainForm
{
    // ---- 常に手前に表示 ------------------------------------------------------------------------

    private ToolStripMenuItem CreateAlwaysOnTopItem() =>
        new(T("常に手前に表示(&W)", "Al&ways on Top"), null, (_, _) => SetAlwaysOnTop(!TopMost));

    private void SetAlwaysOnTop(bool value)
    {
        TopMost = value;
        UpdateShowHook();
        _settings.AlwaysOnTop = value;
        SaveSettings();
        _messageLabel.Text = value ? T("TuckIn をほかのウィンドウより手前に表示します", "TuckIn stays on top of other windows")
                                   : T("TuckIn を常に手前には表示しません", "TuckIn no longer stays on top");
    }

    // Windows that the shell opens inside TuckIn with no owner, such as a file's Properties, would show
    // behind a TuckIn that stays on top. While it does, such windows are put on top too as they appear.
    private WinEventProc? _showProc;  // kept alive while the hook is set
    private IntPtr _showHook;

    /// <summary>Sets or removes the hook to match <see cref="Form.TopMost"/>; removes it once TuckIn is closing.</summary>
    private void UpdateShowHook(bool closing = false)
    {
        if (TopMost && !closing && _showHook == IntPtr.Zero)
        {
            _showProc = OnWindowShown;
            _showHook = SetWinEventHook(EVENT_OBJECT_SHOW, EVENT_OBJECT_SHOW, IntPtr.Zero, _showProc,
                (uint)Environment.ProcessId, 0, WINEVENT_OUTOFCONTEXT);
        }
        else if ((!TopMost || closing) && _showHook != IntPtr.Zero)
        {
            UnhookWinEvent(_showHook);
            _showHook = IntPtr.Zero;
            _showProc = null;
        }
    }

    private void OnWindowShown(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != OBJID_WINDOW || idChild != 0 || hwnd == IntPtr.Zero || !TopMost || hwnd == Handle) return;
        // Top-level windows only. Properties is owned by a hidden window of the shell, which does not keep
        // it above TuckIn; TuckIn's own dialogs show above it anyway, so being on top changes nothing for them.
        if (GetAncestor(hwnd, GA_ROOT) != hwnd) return;
        long style = GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64();
        long exStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        // Windows with a title bar only: not menus, tooltips or drop-downs.
        if ((style & WS_CAPTION) != WS_CAPTION || (exStyle & WS_EX_TOPMOST) != 0) return;
        SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    private delegate void WinEventProc(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    private const uint EVENT_OBJECT_SHOW = 0x8002;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const int OBJID_WINDOW = 0;
    private const uint GA_ROOT = 2;
    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;
    private const long WS_CAPTION = 0x00C00000;
    private const long WS_EX_TOPMOST = 0x00000008;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmod, WinEventProc proc, uint process, uint thread, uint flags);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hook);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    // ---- the main window's default position -------------------------------------------------------

    /// <summary>The main window's position when it is neither maximized nor minimized.</summary>
    private Rectangle NormalBounds => WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;

    private void SetDefaultMainPosition()
    {
        _settings.DefaultMainWindow = WindowRect.From(NormalBounds);
        _settings.DefaultMainMaximized = WindowState == FormWindowState.Maximized;
        SaveSettings();
        _messageLabel.Text = T("今の位置を、メインウィンドウの既定の位置にしました", "This is now the main window's default position");
    }

    /// <summary>The saved default position, unless no screen shows any of it now (another monitor setup).</summary>
    private Rectangle? DefaultMainBounds =>
        _settings.DefaultMainWindow?.ToRectangle() is { Width: > 200, Height: > 150 } rect &&
        Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(rect)) ? rect : null;

    private void MoveToDefaultMainPosition()
    {
        if (DefaultMainBounds is not { } rect)
        {
            SystemSounds.Beep.Play();
            return;
        }
        if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
        Bounds = rect;
        if (_settings.DefaultMainMaximized) WindowState = FormWindowState.Maximized;
        _messageLabel.Text = T("メインウィンドウを既定の位置に戻しました", "Moved the main window to its default position");
    }

    // ---- folder windows: what is saved, and opening them again ----------------------------------

    private List<ExplorerChildForm> FolderWindows => MdiChildren.OfType<ExplorerChildForm>().ToList();

    /// <summary>The folder windows as they are now, and which of them is active (-1: none).</summary>
    private (List<ChildWindowState> Windows, int Active) CaptureFolderWindows()
    {
        var explorers = FolderWindows;
        var states = explorers.Select(c => new ChildWindowState
        {
            Path = c.CurrentPath,
            Bounds = WindowRect.From(c.WindowState == FormWindowState.Normal ? c.Bounds : c.RestoreBounds),
            Maximized = c.WindowState == FormWindowState.Maximized,
            Minimized = c.WindowState == FormWindowState.Minimized,
            Splitter = c.SplitterDistance,
            SortKey = c.Sort.Key,
            SortDescending = c.Sort.Descending,
        }).ToList();
        int active = ActiveMdiChild is ExplorerChildForm current ? explorers.IndexOf(current) : -1;
        return (states, active);
    }

    /// <summary>Opens folder windows where they were. A folder that is gone shows its error in its window.</summary>
    private void OpenFolderWindows(IReadOnlyList<ChildWindowState> states, int active)
    {
        var opened = new List<Form>();
        foreach (var state in states)
        {
            var child = new ExplorerChildForm(this, state.Path, null, state.Splitter, new SortOrder(state.SortKey, state.SortDescending)) { MdiParent = this };
            if (state.Bounds?.ToRectangle() is { Width: > 50, Height: > 50 } rect)
            {
                child.StartPosition = FormStartPosition.Manual;
                child.Bounds = rect;
            }
            else
            {
                SizeNewChild(child);
            }
            child.Show();
            if (state.Minimized) child.WindowState = FormWindowState.Minimized;
            opened.Add(child);
        }

        if (active >= 0 && active < opened.Count) opened[active].Activate();
        if (states.Any(s => s.Maximized) && ActiveMdiChild != null) ActiveMdiChild.WindowState = FormWindowState.Maximized;
    }

    // ---- 配置 ----------------------------------------------------------------------------------

    /// <summary>ウィンドウ → 配置: save, organize, and the saved layouts (rebuilt each time it opens).</summary>
    private ToolStripMenuItem CreateLayoutMenu()
    {
        var menu = new ToolStripMenuItem(T("配置(&L)", "&Layouts"));
        menu.DropDownItems.Add(new ToolStripMenuItem()); // a submenu shows its arrow only when it has items
        menu.DropDownOpening += (_, _) => RebuildLayoutMenu(menu);
        return menu;
    }

    private void RebuildLayoutMenu(ToolStripMenuItem menu)
    {
        foreach (ToolStripItem old in menu.DropDownItems.Cast<ToolStripItem>().ToList()) old.Dispose();
        menu.DropDownItems.Clear();

        var save = Item(T("今の配置を保存(&S)...", "&Save Current Layout..."), Keys.None, (_, _) => SaveLayout());
        save.Enabled = FolderWindows.Count > 0;
        var organize = Item(T("配置の整理(&O)...", "&Organize Layouts..."), Keys.None, (_, _) => OrganizeLayouts());
        organize.Enabled = _settings.Layouts.Count > 0;
        menu.DropDownItems.Add(save);
        menu.DropDownItems.Add(organize);

        var layouts = _settings.Layouts;
        if (layouts.Count > 0) menu.DropDownItems.Add(new ToolStripSeparator());
        for (int i = 0; i < layouts.Count; i++)
        {
            var layout = layouts[i];
            string text = layout.Name.Replace("&", "&&");
            menu.DropDownItems.Add(new ToolStripMenuItem(i < 9 ? $"&{i + 1}  {text}" : $"    {text}", null, (_, _) => OpenLayout(layout))
            {
                ToolTipText = LayoutSummary(layout),
            });
        }
        menu.DropDown.ShowItemToolTips = true;
    }

    /// <summary>The folders of a layout, one per line, for the menu's tooltip.</summary>
    private static string LayoutSummary(WindowLayout layout) => string.Join(Environment.NewLine, layout.Windows.Select(w => w.Path));

    private void SaveLayout()
    {
        var (windows, active) = CaptureFolderWindows();
        if (windows.Count == 0)
        {
            SystemSounds.Beep.Play();
            return;
        }

        string suggested = _settings.Layouts.Count == 0 ? T("配置 1", "Layout 1") : NextLayoutName();
        using var dlg = new LayoutNameDialog(_settings.Layouts.Select(l => l.Name).ToList(), suggested);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        string name = dlg.LayoutName;

        var layout = new WindowLayout { Name = name, Windows = windows, ActiveWindow = active };
        int existing = _settings.Layouts.FindIndex(l => string.Equals(l.Name, name, StringComparison.CurrentCultureIgnoreCase));
        if (existing >= 0)
        {
            var answer = MessageBox.Show(this,
                T($"配置「{_settings.Layouts[existing].Name}」はもうあります。今の配置で置き換えますか?",
                  $"A layout named \"{_settings.Layouts[existing].Name}\" already exists. Replace it with the current layout?"),
                "TuckIn", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;
            _settings.Layouts[existing] = layout;
        }
        else
        {
            _settings.Layouts.Add(layout);
        }
        SaveSettings();
        _messageLabel.Text = T($"配置「{name}」を保存しました(ウィンドウ {windows.Count} 個)",
                               windows.Count == 1 ? $"Saved the layout \"{name}\" (1 window)" : $"Saved the layout \"{name}\" ({windows.Count} windows)");
    }

    /// <summary>配置 2, 配置 3 … : the first number not taken.</summary>
    private string NextLayoutName()
    {
        for (int n = 1; ; n++)
        {
            string name = T($"配置 {n}", $"Layout {n}");
            if (!_settings.Layouts.Any(l => string.Equals(l.Name, name, StringComparison.CurrentCultureIgnoreCase))) return name;
        }
    }

    /// <summary>Closes the folder windows and opens the layout's. Search results stay open.</summary>
    private void OpenLayout(WindowLayout layout)
    {
        if (layout.Windows.Count == 0) return;
        foreach (var child in FolderWindows) child.Close();
        // A maximized search window would make the new windows open maximized too.
        if (!layout.Windows.Any(w => w.Maximized)) RestoreMaximized();
        OpenFolderWindows(layout.Windows, layout.ActiveWindow);
        _messageLabel.Text = T($"配置「{layout.Name}」に戻しました", $"Opened the layout \"{layout.Name}\"");
    }

    private void OrganizeLayouts()
    {
        using var dlg = new LayoutsDialog(_settings.Layouts);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _settings.Layouts = dlg.Result;
        SaveSettings();
    }
}
