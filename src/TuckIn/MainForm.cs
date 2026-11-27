using System.Media;
using System.Reflection;
using System.Runtime.InteropServices;

namespace TuckIn;

/// <summary>The MDI frame: menus, status bar, window arrangement and the saved session.</summary>
internal sealed class MainForm : Form
{
    private readonly string _dataDir;
    private readonly AppSettings _settings;
    private readonly IReadOnlyList<string> _startupFolders;
    private readonly ToolStripStatusLabel _statusLabel;   // the active window's item count and selection
    private readonly ToolStripStatusLabel _messageLabel;  // result of the last command (copy, paste …)
    private readonly List<ToolStripMenuItem> _columnItems = new();
    private readonly ToolStripMenuItem _favoritesMenu = new("よく使うフォルダ(&B)");
    private IFileWindow? _statusSource;

    public MainForm(string dataDir, IReadOnlyList<string> startupFolders)
    {
        _dataDir = dataDir;
        _startupFolders = startupFolders;
        _settings = AppSettings.Load(dataDir);
        _settings.ListColumns = Math.Clamp(_settings.ListColumns, 1, 4);

        Text = "TuckIn";
        IsMdiContainer = true;
        using (var iconStream = typeof(MainForm).Assembly.GetManifestResourceStream("TuckIn.ico"))
        {
            if (iconStream != null) Icon = new Icon(iconStream);
        }

        var statusStrip = new StatusStrip();
        _statusLabel = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
        _messageLabel = new ToolStripStatusLabel { TextAlign = ContentAlignment.MiddleRight };
        statusStrip.Items.Add(_statusLabel);
        statusStrip.Items.Add(_messageLabel);
        var menu = BuildMenu();
        MainMenuStrip = menu;
        Controls.Add(statusStrip);
        Controls.Add(menu);

        MdiChildActivate += (_, _) => OnActiveChildChanged();
        ApplyMainBounds();
    }

    public int ListColumns => _settings.ListColumns;

    /// <summary>The order new folder windows start with.</summary>
    public SortOrder DefaultSort => new(_settings.SortKey, _settings.SortDescending);

    /// <summary>Makes the order just chosen in a window the one new windows start with.</summary>
    public void RememberSort(SortOrder order)
    {
        _settings.SortKey = order.Key;
        _settings.SortDescending = order.Descending;
    }

    private MdiClient? MdiClientArea => Controls.OfType<MdiClient>().FirstOrDefault();

    // ---- menus -------------------------------------------------------------------------

    private static ToolStripMenuItem Item(string text, Keys keys, EventHandler onClick)
    {
        var item = new ToolStripMenuItem(text, null, onClick);
        if (keys != Keys.None) item.ShortcutKeys = keys;
        return item;
    }

    private MenuStrip BuildMenu()
    {
        var file = new ToolStripMenuItem("ファイル(&F)");
        file.DropDownItems.AddRange(new ToolStripItem[]
        {
            Item("新しいウィンドウ(&N)", Keys.Control | Keys.N, (_, _) => OpenExplorer(CurrentFolder())),
            Item("閉じる(&C)", Keys.Control | Keys.W, (_, _) => ActiveMdiChild?.Close()),
            new ToolStripSeparator(),
            Item("新しいフォルダを作成(&F)", Keys.Control | Keys.Shift | Keys.N, (_, _) => (ActiveMdiChild as ExplorerChildForm)?.CreateNewFolder()),
            Item("名前の変更(&M)", Keys.F2, (_, _) => (ActiveMdiChild as ExplorerChildForm)?.BeginRename()),
            Item("削除(&D)", Keys.Delete, (_, _) => DeleteInActiveWindow(permanent: false)),
            Item("完全に削除(&E)", Keys.Shift | Keys.Delete, (_, _) => DeleteInActiveWindow(permanent: true)),
            new ToolStripSeparator(),
            Item("終了(&X)", Keys.None, (_, _) => Close()),
        });

        var edit = new ToolStripMenuItem("編集(&E)");
        edit.DropDownItems.AddRange(new ToolStripItem[]
        {
            Item("切り取り(&T)", Keys.Control | Keys.X, (_, _) => CopyFilesToClipboard(cut: true)),
            Item("コピー(&C)", Keys.Control | Keys.C, (_, _) => CopyFilesToClipboard(cut: false)),
            Item("貼り付け(&P)", Keys.Control | Keys.V, (_, _) => Paste(null)),
            new ToolStripSeparator(),
            Item("フルパスをコピー(&F)", Keys.Control | Keys.Shift | Keys.C, (_, _) => CopyPaths(fullPath: true)),
            Item("ファイル名をコピー(&N)", Keys.Control | Keys.Alt | Keys.C, (_, _) => CopyPaths(fullPath: false)),
            new ToolStripSeparator(),
            Item("すべて選択(&A)", Keys.Control | Keys.A, (_, _) => (ActiveMdiChild as IFileWindow)?.SelectAll()),
        });

        var columns = new ToolStripMenuItem("列数(&L)");
        for (int n = 1; n <= 4; n++)
        {
            int value = n;
            var item = new ToolStripMenuItem($"{n} 列(&{n})", null, (_, _) => SetListColumns(value))
            {
                Checked = n == _settings.ListColumns,
            };
            _columnItems.Add(item);
            columns.DropDownItems.Add(item);
        }
        var sort = new ToolStripMenuItem("並べ替え(&O)");
        sort.DropDownItems.AddRange(ExplorerChildForm.CreateSortMenuItems(() => ActiveMdiChild as ExplorerChildForm, RememberSort));
        sort.DropDownOpening += (_, _) => ExplorerChildForm.UpdateSortMenuItems(sort.DropDownItems, ActiveMdiChild as ExplorerChildForm);
        var view = new ToolStripMenuItem("表示(&V)");
        view.DropDownItems.AddRange(new ToolStripItem[]
        {
            Item("上のフォルダへ(&U)", Keys.Alt | Keys.Up, (_, _) => (ActiveMdiChild as ExplorerChildForm)?.GoUp()),
            Item("最新の情報に更新(&R)", Keys.F5, (_, _) => (ActiveMdiChild as IFileWindow)?.RefreshContents()),
            new ToolStripSeparator(),
            sort,
            columns,
        });

        var search = new ToolStripMenuItem("検索(&S)");
        search.DropDownItems.Add(Item("ファイル名で検索(&F)...", Keys.Control | Keys.F, (_, _) => OpenSearch(null)));

        var window = new ToolStripMenuItem("ウィンドウ(&W)");
        window.DropDownItems.AddRange(new ToolStripItem[]
        {
            Item("重ねて表示(&C)", Keys.None, (_, _) => Arrange(MdiLayout.Cascade)),
            Item("上下に並べる(&H)", Keys.None, (_, _) => Arrange(MdiLayout.TileHorizontal)),
            Item("左右に並べる(&V)", Keys.None, (_, _) => Arrange(MdiLayout.TileVertical)),
            Item("格子状に並べる(&G)", Keys.None, (_, _) => ArrangeGrid()),
            Item("アイコンの整列(&A)", Keys.None, (_, _) => LayoutMdi(MdiLayout.ArrangeIcons)),
        });

        var help = new ToolStripMenuItem("ヘルプ(&H)");
        help.DropDownItems.Add(Item("バージョン情報(&A)", Keys.None, (_, _) => ShowAbout()));

        var menu = new MenuStrip { MdiWindowListItem = window };
        RebuildFavoritesMenu();
        menu.Items.AddRange(new ToolStripItem[] { file, edit, view, _favoritesMenu, search, window, help });
        return menu;
    }

    private void SetListColumns(int n)
    {
        _settings.ListColumns = n;
        for (int i = 0; i < _columnItems.Count; i++) _columnItems[i].Checked = i + 1 == n;
        foreach (var child in MdiChildren.OfType<ExplorerChildForm>()) child.ListColumns = n;
    }

    private void ShowAbout()
    {
        string version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "";
        MessageBox.Show(this, $"TuckIn {version}\nファイルマネージャー", "バージョン情報",
            MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    // ---- child windows ---------------------------------------------------------------------

    private string CurrentFolder() => (ActiveMdiChild as ExplorerChildForm)?.CurrentPath ?? FolderTreeView.HomePath;

    // ---- よく使うフォルダ ---------------------------------------------------------------------

    /// <summary>
    /// Rebuilds the menu whenever the list changes, so Ctrl+1 … Ctrl+9 work without opening it.
    /// </summary>
    private void RebuildFavoritesMenu()
    {
        foreach (ToolStripItem old in _favoritesMenu.DropDownItems) old.Image?.Dispose();
        _favoritesMenu.DropDownItems.Clear();
        _favoritesMenu.DropDown.ShowItemToolTips = true;

        _favoritesMenu.DropDownItems.Add(Item("このフォルダを登録(&A)", Keys.Control | Keys.D, (_, _) =>
            AddFavorite((ActiveMdiChild as ExplorerChildForm)?.CurrentPath)));
        _favoritesMenu.DropDownItems.Add(Item("整理(&O)...", Keys.None, (_, _) => OrganizeFavorites()));

        var favorites = _settings.Favorites;
        if (favorites.Count > 0) _favoritesMenu.DropDownItems.Add(new ToolStripSeparator());
        for (int i = 0; i < favorites.Count; i++)
        {
            var favorite = favorites[i];
            string text = favorite.Name.Replace("&", "&&");
            var item = new ToolStripMenuItem(i < 9 ? $"&{i + 1}  {text}" : $"    {text}")
            {
                ToolTipText = favorite.Path,
                Image = IconCache.Shared.Get(favorite.Path, isDirectory: true)?.ToBitmap(),
            };
            if (i < 9) item.ShortcutKeys = Keys.Control | (Keys.D1 + i);
            item.Click += (_, _) => GoToFavorite(favorite);
            _favoritesMenu.DropDownItems.Add(item);
        }
    }

    /// <summary>Registers <paramref name="path"/> under its folder name, unless it is already there.</summary>
    public void AddFavorite(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            SystemSounds.Beep.Play();
            return;
        }
        if (_settings.Favorites.FirstOrDefault(f => PathUtil.SamePath(f.Path, path)) is { } existing)
        {
            _messageLabel.Text = $"「{existing.Name}」はもう登録されています";
            return;
        }
        var favorite = new FavoriteFolder { Name = FavoriteFolder.DefaultName(path), Path = path };
        _settings.Favorites.Add(favorite);
        SaveSettings();
        RebuildFavoritesMenu();
        _messageLabel.Text = $"「{favorite.Name}」をよく使うフォルダに登録しました";
    }

    /// <summary>
    /// Shows the folder in the active window (Shift: in a new window). A folder that has gone
    /// missing can be taken off the list right away.
    /// </summary>
    private void GoToFavorite(FavoriteFolder favorite)
    {
        bool newWindow = (ModifierKeys & Keys.Shift) != 0;
        if (!Directory.Exists(favorite.Path))
        {
            var answer = MessageBox.Show(this,
                $"フォルダが見つかりません。\n{favorite.Path}\n\n「{favorite.Name}」をよく使うフォルダから外しますか?",
                "TuckIn", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (answer == DialogResult.Yes)
            {
                _settings.Favorites.Remove(favorite);
                SaveSettings();
                RebuildFavoritesMenu();
            }
            return;
        }

        if (!newWindow && ActiveMdiChild is ExplorerChildForm explorer)
        {
            explorer.Navigate(favorite.Path);
            explorer.FocusList();
        }
        else
        {
            OpenExplorer(favorite.Path);
        }
    }

    private void OrganizeFavorites()
    {
        using var dlg = new FavoritesDialog(_settings.Favorites, (ActiveMdiChild as ExplorerChildForm)?.CurrentPath);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _settings.Favorites = dlg.Result;
        SaveSettings();
        RebuildFavoritesMenu();
    }

    public ExplorerChildForm OpenExplorer(string path, string? focusName = null)
    {
        var child = new ExplorerChildForm(this, path, focusName) { MdiParent = this };
        SizeNewChild(child);
        child.Show();
        return child;
    }

    /// <summary>New windows take three quarters of the frame; Windows still picks the cascaded position.</summary>
    private void SizeNewChild(Form child)
    {
        if (MdiClientArea is not { } client) return;
        var area = client.ClientSize;
        child.Size = new Size(Math.Max(LogicalToDeviceUnits(400), area.Width * 3 / 4),
            Math.Max(LogicalToDeviceUnits(300), area.Height * 3 / 4));
    }

    public void OpenSearch(string? origin)
    {
        origin ??= (ActiveMdiChild as IFileWindow)?.SearchOrigin ?? FolderTreeView.HomePath;
        using var dlg = new SearchDialog(origin, _settings.SearchOrigins, _settings.SearchPatterns, _settings.SearchIncludeSubfolders);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        AppSettings.PushHistory(_settings.SearchOrigins, dlg.Origin);
        AppSettings.PushHistory(_settings.SearchPatterns, dlg.Pattern);
        _settings.SearchIncludeSubfolders = dlg.IncludeSubfolders;
        SaveSettings();

        var result = new SearchResultForm(this, dlg.Origin, dlg.Pattern, dlg.IncludeSubfolders) { MdiParent = this };
        SizeNewChild(result);
        result.Show();
    }

    private void Arrange(MdiLayout layout)
    {
        RestoreMaximized();
        LayoutMdi(layout);
    }

    private void RestoreMaximized()
    {
        foreach (var child in MdiChildren)
            if (child.WindowState == FormWindowState.Maximized) child.WindowState = FormWindowState.Normal;
    }

    /// <summary>Tiles the open windows in a grid: 4 → 2×2, 5 → 3 + 2, 9 → 3×3 …</summary>
    private void ArrangeGrid()
    {
        RestoreMaximized();
        var kids = MdiChildren.Where(f => f.Visible && f.WindowState != FormWindowState.Minimized).ToArray();
        if (kids.Length == 0 || MdiClientArea is not { } client) return;
        var area = client.ClientRectangle;
        int cols = (int)Math.Ceiling(Math.Sqrt(kids.Length));
        int rows = (kids.Length + cols - 1) / cols;
        int rowHeight = area.Height / rows;
        for (int i = 0; i < kids.Length; i++)
        {
            int r = i / cols;
            int inRow = r == rows - 1 ? kids.Length - cols * (rows - 1) : cols;
            int c = i % cols;
            int width = area.Width / inRow;
            kids[i].Bounds = new Rectangle(area.X + c * width, area.Y + r * rowHeight, width, rowHeight);
        }
    }

    // ---- copy and move ----------------------------------------------------------------------

    /// <summary>Puts the selected files on the clipboard for pasting here or in Explorer.</summary>
    public void CopyFilesToClipboard(bool cut)
    {
        if (ActiveMdiChild is not IFileWindow window) return;
        var paths = window.GetTargetPaths();
        if (paths.Count == 0)
        {
            SystemSounds.Beep.Play();
            return;
        }
        SetClipboardFiles(paths, cut);
    }

    public void SetClipboardFiles(IReadOnlyList<string> paths, bool cut)
    {
        _messageLabel.Text = FileClipboard.Set(paths, cut)
            ? $"{paths.Count} 個の項目を{(cut ? "切り取りました" : "コピーしました")}。貼り付け先で Ctrl+V を押してください"
            : "クリップボードにコピーできませんでした（ほかのアプリが使用中です）";
    }

    /// <summary>Pastes files from the clipboard into <paramref name="destination"/>, or the active window's folder.</summary>
    public void Paste(string? destination)
    {
        destination ??= (ActiveMdiChild as ExplorerChildForm)?.CurrentPath;
        if (destination == null || FileClipboard.Get() is not { } clip)
        {
            SystemSounds.Beep.Play();
            return;
        }
        RunFileOperation(clip.Cut ? FileOpKind.Move : FileOpKind.Copy, clip.Paths, destination, clearClipboardAfter: clip.Cut);
    }

    /// <summary>
    /// Copies or moves through Windows' copy engine, then refreshes the windows showing the
    /// destination and selects what arrived there.
    /// </summary>
    public async void RunFileOperation(FileOpKind kind, IReadOnlyList<string> sources, string destination, bool clearClipboardAfter = false)
    {
        // Moving an item into the folder it is already in does nothing.
        var list = kind == FileOpKind.Move
            ? sources.Where(s => !PathUtil.SamePath(Path.GetDirectoryName(s), destination)).ToList()
            : sources.ToList();
        if (list.Count == 0) return;

        string verb = kind == FileOpKind.Copy ? "コピー" : "移動";
        _messageLabel.Text = $"{list.Count} 個の項目を{verb}しています…";
        var before = ListNames(destination);
        var sourceFolders = list.Select(s => Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(s)) ?? "");
        var operation = StartTracking(new RunningOperation(
            kind == FileOpKind.Copy ? OperationKind.Copy : OperationKind.Move, list.Count, sourceFolders.Append(destination), destination));
        bool completed;
        try
        {
            completed = await FileOperations.RunAsync(kind, list, destination, Handle, operation);
        }
        catch (Exception ex)
        {
            FinishTracking(operation, OperationState.Failed);
            _messageLabel.Text = $"{verb}できませんでした";
            MessageBox.Show(this, $"{verb}できませんでした。\n\n{ex.Message}", "TuckIn", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (IsDisposed) return;
        FinishTracking(operation, completed ? OperationState.Completed : OperationState.Cancelled);

        if (completed && clearClipboardAfter) FileClipboard.Clear();

        // Select what arrived: new names (such as "a - コピー.txt"), or the original names when
        // existing files were replaced.
        var added = ListNames(destination).Where(n => !before.Contains(n)).ToList();
        var names = added.Count > 0
            ? added
            : list.Select(s => Path.GetFileName(Path.TrimEndingDirectorySeparator(s))).ToList();
        var folders = list.Select(s => Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(s)) ?? "").Append(destination);
        NotifyChanged(folders, destination, names);

        // Set last: reloading a window updates the status bar with its selection.
        _messageLabel.Text = completed ? $"{list.Count} 個の項目を{verb}しました" : $"{verb}を中止しました（一部だけ済んでいる場合があります）";
    }

    // ---- operations in progress ----------------------------------------------------------------

    private readonly List<RunningOperation> _operations = new();
    private System.Windows.Forms.Timer? _operationTimer;

    /// <summary>Copies, moves and deletes that are running or finished a moment ago.</summary>
    public IReadOnlyList<RunningOperation> Operations => _operations;

    /// <summary>Raised when an operation starts, makes progress, stops, finishes or goes away.</summary>
    public event EventHandler? OperationsChanged;

    private RunningOperation StartTracking(RunningOperation operation)
    {
        _operations.Add(operation);
        operation.Changed += (_, _) => OnOperationsChanged();
        if (_operationTimer == null)
        {
            // Once a second: notice operations that wait for an answer in a Windows dialog.
            _operationTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _operationTimer.Tick += (_, _) =>
            {
                foreach (var op in _operations.ToList()) op.CheckWaiting();
                FlashIfWaitingInBackground();
            };
        }
        _operationTimer.Start();
        OnOperationsChanged();
        return operation;
    }

    /// <summary>Shows the result for a few seconds, then takes the operation off the windows.</summary>
    private async void FinishTracking(RunningOperation operation, OperationState state, int? doneCount = null)
    {
        operation.Finish(state, doneCount);
        // Say so on the taskbar when TuckIn is in the background.
        if (ActiveForm == null && !IsDisposed) TaskbarProgress.Flash(Handle);
        await Task.Delay(6000);
        if (IsDisposed) return;
        _operations.Remove(operation);
        if (!_operations.Any(o => o.IsActive)) _operationTimer?.Stop();
        OnOperationsChanged();
    }

    private void OnOperationsChanged()
    {
        UpdateTaskbarProgress();
        OperationsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>One bar for everything running: the average progress, yellow while any is waiting.</summary>
    private void UpdateTaskbarProgress()
    {
        if (!IsHandleCreated) return;
        var active = _operations.Where(o => o.IsActive).ToList();
        if (active.Count == 0)
        {
            TaskbarProgress.Set(Handle, TaskbarProgress.State.None);
            return;
        }
        if (active.Any(o => o.State == OperationState.Waiting))
        {
            // A full yellow bar: a yellow bar at the real percentage can be too short to notice (0% while
            // Windows asks "置換またはスキップ" before anything is copied).
            TaskbarProgress.Set(Handle, TaskbarProgress.State.Paused, 100);
            return;
        }
        if (active.All(o => o.Percent < 0))
        {
            TaskbarProgress.Set(Handle, TaskbarProgress.State.Indeterminate);
            return;
        }
        TaskbarProgress.Set(Handle, TaskbarProgress.State.Normal, (int)active.Average(o => Math.Max(0, o.Percent)));
    }

    private bool _flashedForWaiting;

    /// <summary>Flashes the taskbar button once when an operation waits for an answer while TuckIn is in the background.</summary>
    private void FlashIfWaitingInBackground()
    {
        bool waiting = _operations.Any(o => o.State == OperationState.Waiting);
        if (!waiting)
        {
            _flashedForWaiting = false;
            return;
        }
        if (_flashedForWaiting || ActiveForm != null || IsDisposed) return;
        TaskbarProgress.Flash(Handle);
        _flashedForWaiting = true;
    }

    private void DeleteInActiveWindow(bool permanent)
    {
        switch (ActiveMdiChild)
        {
            case ExplorerChildForm explorer:
                explorer.DeleteSelected(permanent);
                break;
            case SearchResultForm search when search.GetTargetPaths() is { Count: > 0 } paths:
                RunDelete(paths, permanent);
                break;
        }
    }

    /// <summary>Deletes to the Recycle Bin (or permanently); Windows asks for confirmation as in Explorer.</summary>
    public async void RunDelete(IReadOnlyList<string> paths, bool permanent)
    {
        if (paths.Count == 0) return;
        var folders = paths.Select(p => Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(p)) ?? "").ToList();
        var operation = StartTracking(new RunningOperation(
            permanent ? OperationKind.Delete : OperationKind.Recycle, paths.Count, folders, null));
        try
        {
            await FileOperations.DeleteAsync(paths, permanent, Handle, operation);
        }
        catch (Exception ex)
        {
            FinishTracking(operation, OperationState.Failed);
            _messageLabel.Text = "削除できませんでした";
            MessageBox.Show(this, $"削除できませんでした。\n\n{ex.Message}", "TuckIn", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (IsDisposed) return;

        int gone = paths.Count(p => !File.Exists(p) && !Directory.Exists(p));
        FinishTracking(operation, gone == paths.Count ? OperationState.Completed : OperationState.Cancelled, gone);
        NotifyChanged(folders);
        foreach (var search in MdiChildren.OfType<SearchResultForm>()) search.RemoveMissing();
        _messageLabel.Text = gone == 0 ? "削除しませんでした"
            : permanent ? $"{gone} 個の項目を完全に削除しました"
            : $"{gone} 個の項目をごみ箱に移動しました";
    }

    /// <summary>Renames through Windows' copy engine, then follows the new name in every window.</summary>
    public async void RunRename(string path, string newName)
    {
        string old = Path.TrimEndingDirectorySeparator(path);
        string parent = Path.GetDirectoryName(old) ?? "";
        string newPath = Path.Combine(parent, newName);
        bool completed;
        try
        {
            completed = await FileOperations.RenameAsync(old, newName, Handle);
        }
        catch (Exception ex)
        {
            _messageLabel.Text = "名前を変更できませんでした";
            MessageBox.Show(this, $"名前を変更できませんでした。\n\n{ex.Message}", "TuckIn", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (IsDisposed) return;

        bool renamed = completed && (File.Exists(newPath) || Directory.Exists(newPath));
        if (renamed)
        {
            foreach (var child in MdiChildren.OfType<ExplorerChildForm>()) child.NotifyRenamed(old, newPath);
        }
        NotifyChanged(new[] { parent }, parent, renamed ? new[] { newName } : null);
        _messageLabel.Text = renamed ? $"名前を「{newName}」に変更しました" : "名前を変更しませんでした";
    }

    /// <summary>Tells every folder window that <paramref name="folders"/> changed.</summary>
    public void NotifyChanged(IEnumerable<string> folders, string? selectIn = null, IReadOnlyList<string>? selectNames = null)
    {
        var list = folders.Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var child in MdiChildren.OfType<ExplorerChildForm>()) child.NotifyChanged(list, selectIn, selectNames);
    }

    // ---- keys while editing a name -----------------------------------------------------------

    [DllImport("user32.dll")]
    private static extern IntPtr GetFocus();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder className, int maxCount);

    /// <summary>True while a text box (such as an in-place name editor) has the keyboard focus.</summary>
    private static bool IsTextEditing()
    {
        var hwnd = GetFocus();
        if (hwnd == IntPtr.Zero) return false;
        var name = new System.Text.StringBuilder(64);
        GetClassName(hwnd, name, name.Capacity);
        return name.ToString().Contains("EDIT", StringComparison.OrdinalIgnoreCase);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // While a name is being edited, Delete, F2, Ctrl+C / X / V / A and the like belong to the
        // edit box, not to the menu commands.
        if (IsTextEditing()) return false;
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private static HashSet<string> ListNames(string folder)
    {
        try
        {
            return new HashSet<string>(Directory.EnumerateFileSystemEntries(folder).Select(Path.GetFileName)!, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    // ---- clipboard ------------------------------------------------------------------------

    /// <summary>Copies the selected items of the active window, one per line.</summary>
    public void CopyPaths(bool fullPath)
    {
        if (ActiveMdiChild is not IFileWindow window) return;
        var paths = window.GetTargetPaths();
        if (paths.Count == 0)
        {
            SystemSounds.Beep.Play();
            return;
        }
        var lines = fullPath ? paths : paths.Select(p => Path.GetFileName(Path.TrimEndingDirectorySeparator(p))).ToList();
        CopyLines(lines, fullPath ? "フルパス" : "ファイル名");
    }

    public void CopyLines(IReadOnlyList<string> lines, string what)
    {
        try
        {
            Clipboard.SetDataObject(string.Join("\r\n", lines), true, 5, 100);
            _messageLabel.Text = $"{lines.Count} 件の{what}をコピーしました";
        }
        catch (ExternalException)
        {
            _messageLabel.Text = "クリップボードにコピーできませんでした（ほかのアプリが使用中です）";
        }
    }

    // ---- status bar -------------------------------------------------------------------------

    private void OnActiveChildChanged()
    {
        if (_statusSource != null) _statusSource.StatusChanged -= OnChildStatusChanged;
        _statusSource = ActiveMdiChild as IFileWindow;
        if (_statusSource != null) _statusSource.StatusChanged += OnChildStatusChanged;
        _statusLabel.Text = _statusSource?.StatusText ?? "";
    }

    private void OnChildStatusChanged(object? sender, EventArgs e)
    {
        if (sender == _statusSource) _statusLabel.Text = _statusSource!.StatusText;
    }

    // ---- session ---------------------------------------------------------------------------

    private void ApplyMainBounds()
    {
        if (_settings.MainWindow?.ToRectangle() is { Width: > 200, Height: > 150 } rect &&
            Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(rect)))
        {
            StartPosition = FormStartPosition.Manual;
            Bounds = rect;
            if (_settings.MainMaximized) WindowState = FormWindowState.Maximized;
        }
        else
        {
            StartPosition = FormStartPosition.WindowsDefaultLocation;
            Size = new Size(LogicalToDeviceUnits(1280), LogicalToDeviceUnits(800));
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        RestoreSession();
    }

    private void RestoreSession()
    {
        if (_startupFolders.Count > 0)
        {
            foreach (var folder in _startupFolders) OpenExplorer(folder);
            LayoutMdi(MdiLayout.TileVertical);
            return;
        }

        var states = _settings.Windows.Where(w => w.Path.Length > 0).ToList();
        if (states.Count == 0)
        {
            OpenExplorer(FolderTreeView.HomePath);
            LayoutMdi(MdiLayout.TileVertical);
            return;
        }

        var opened = new List<Form>();
        foreach (var state in states)
        {
            var child = new ExplorerChildForm(this, state.Path, null, state.Splitter, new SortOrder(state.SortKey, state.SortDescending)) { MdiParent = this };
            if (state.Bounds?.ToRectangle() is { Width: > 50, Height: > 50 } rect)
            {
                child.StartPosition = FormStartPosition.Manual;
                child.Bounds = rect;
            }
            child.Show();
            if (state.Minimized) child.WindowState = FormWindowState.Minimized;
            opened.Add(child);
        }

        if (_settings.ActiveWindow >= 0 && _settings.ActiveWindow < opened.Count) opened[_settings.ActiveWindow].Activate();
        if (states.Any(s => s.Maximized) && ActiveMdiChild != null) ActiveMdiChild.WindowState = FormWindowState.Maximized;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.Cancel) return;

        _settings.MainMaximized = WindowState == FormWindowState.Maximized;
        _settings.MainWindow = WindowRect.From(WindowState == FormWindowState.Normal ? Bounds : RestoreBounds);
        var explorers = MdiChildren.OfType<ExplorerChildForm>().ToList();
        _settings.Windows = explorers.Select(c => new ChildWindowState
        {
            Path = c.CurrentPath,
            Bounds = WindowRect.From(c.WindowState == FormWindowState.Normal ? c.Bounds : c.RestoreBounds),
            Maximized = c.WindowState == FormWindowState.Maximized,
            Minimized = c.WindowState == FormWindowState.Minimized,
            Splitter = c.SplitterDistance,
            SortKey = c.Sort.Key,
            SortDescending = c.Sort.Descending,
        }).ToList();
        _settings.ActiveWindow = ActiveMdiChild is ExplorerChildForm active ? explorers.IndexOf(active) : -1;
        SaveSettings();
    }

    private void SaveSettings() => _settings.Save(_dataDir);
}
