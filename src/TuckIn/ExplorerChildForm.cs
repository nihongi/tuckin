namespace TuckIn;

/// <summary>An MDI child: folder tree on the left, the folder's contents on the right.</summary>
internal sealed class ExplorerChildForm : Form, IFileWindow
{
    private readonly MainForm _main;
    private readonly SplitContainer _split;
    private readonly FolderTreeView _tree;
    private readonly FileListView _list;
    private readonly System.Windows.Forms.Timer _reloadTimer;
    private readonly string _initialPath;
    private readonly string? _initialFocus;
    private readonly int _initialSplitter;
    private FileSystemWatcher? _watcher;
    private string _path = "";
    private string _status = "";
    private string? _error;

    public event EventHandler? StatusChanged;

    public ExplorerChildForm(MainForm main, string path, string? focusName = null, int splitterDistance = 0)
    {
        _main = main;
        _initialPath = path;
        _initialFocus = focusName;
        _initialSplitter = splitterDistance;
        Text = path;
        ShowIcon = false;

        _tree = new FolderTreeView { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, Font = UiFonts.List };
        _list = new FileListView { Dock = DockStyle.Fill, Font = UiFonts.List, ColumnsPerView = main.ListColumns };
        _split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterWidth = 4 };
        _split.Panel1.Controls.Add(_tree);
        _split.Panel2.Controls.Add(_list);
        Controls.Add(_split);

        _tree.FolderSelected += (_, p) =>
        {
            Navigate(p, syncTree: false);
        };
        _tree.ContextMenuStrip = BuildTreeMenu();
        _list.ContextMenuStrip = BuildListMenu();
        _list.ItemActivated += (_, item) => ActivateItem(item);
        _list.NavigateUpRequested += (_, _) => GoUp();
        _list.SelectionChanged += (_, _) => UpdateStatus();

        _reloadTimer = new System.Windows.Forms.Timer { Interval = 300 };
        _reloadTimer.Tick += (_, _) =>
        {
            _reloadTimer.Stop();
            Reload();
        };
    }

    public string CurrentPath => _path;

    public int SplitterDistance => _split.SplitterDistance;

    public string SearchOrigin => _tree.SelectedPath ?? _path;

    public string StatusText => _status;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int ListColumns
    {
        get => _list.ColumnsPerView;
        set => _list.ColumnsPerView = value;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        _split.Panel1MinSize = LogicalToDeviceUnits(60);
        _split.SplitterDistance = _initialSplitter > 0 ? _initialSplitter : LogicalToDeviceUnits(240);
        _tree.LoadRoots();
        Navigate(ExistingAncestor(_initialPath), _initialFocus);
        _list.Focus();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _list.Focus();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _watcher?.Dispose();
        _reloadTimer.Dispose();
        base.OnFormClosed(e);
    }

    // ---- navigation -------------------------------------------------------------------

    private static string ExistingAncestor(string path)
    {
        try
        {
            var dir = new DirectoryInfo(path);
            while (dir != null && !dir.Exists) dir = dir.Parent;
            if (dir != null) return dir.FullName;
        }
        catch (Exception)
        {
            // Invalid path: fall back to the home folder.
        }
        return FolderTreeView.HomePath;
    }

    /// <summary>Shows <paramref name="path"/>. An unreadable folder is shown empty with the error in the status bar.</summary>
    public void Navigate(string path, string? focusName = null, bool syncTree = true)
    {
        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception)
        {
            return;
        }

        _path = full;
        Text = full;
        _list.SetItems(ReadEntries(full), focusName, null);
        if (syncTree) _tree.SelectPath(full);
        StartWatching(full);
        UpdateStatus();
    }

    /// <summary>Re-reads the current folder keeping the selection, focus and scroll position.</summary>
    public void Reload()
    {
        if (_path.Length == 0) return;
        if (!Directory.Exists(_path))
        {
            Navigate(ExistingAncestor(_path));
            return;
        }
        var selected = _list.SelectedItems.Select(x => x.Name).ToList();
        if (_list.FocusedItem is { IsParent: true } && selected.Count == 0) selected.Add("..");
        string? focus = _list.FocusedItem?.Name;
        _list.SetItems(ReadEntries(_path), focus, selected);
        UpdateStatus();
    }

    public void RefreshContents()
    {
        _tree.RefreshSelected();
        Reload();
    }

    private List<FileEntry> ReadEntries(string path)
    {
        var list = new List<FileEntry>();
        var dir = new DirectoryInfo(path);
        _error = null;
        try
        {
            foreach (var info in dir.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0 }))
            {
                if (!FileEntry.IsProtected(info.Attributes)) list.Add(FileEntry.FromInfo(info));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            _error = ex.Message;
        }
        list.Sort(FileEntry.Compare);
        if (dir.Parent != null)
        {
            DateTime time;
            try { time = dir.LastWriteTime; } catch { time = default; }
            list.Insert(0, FileEntry.CreateParent(dir.Parent.FullName, time));
        }
        return list;
    }

    public void GoUp()
    {
        var parent = Directory.GetParent(Path.TrimEndingDirectorySeparator(_path));
        if (parent != null) Navigate(parent.FullName, Path.GetFileName(Path.TrimEndingDirectorySeparator(_path)));
    }

    private void ActivateItem(FileEntry item)
    {
        if (item.IsParent) GoUp();
        else if (item.IsDirectory) Navigate(item.FullPath);
        else Shell.Open(item.FullPath, this);
    }

    // ---- file system watching -----------------------------------------------------------

    private void StartWatching(string path)
    {
        _watcher?.Dispose();
        _watcher = null;
        _reloadTimer.Stop();
        if (_error != null) return;
        try
        {
            var w = new FileSystemWatcher(path)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size |
                               NotifyFilters.LastWrite | NotifyFilters.Attributes,
                SynchronizingObject = this,
            };
            w.Changed += (_, _) => ScheduleReload();
            w.Created += (_, _) => ScheduleReload();
            w.Deleted += (_, _) => ScheduleReload();
            w.Renamed += (_, _) => ScheduleReload();
            w.Error += (_, _) => ScheduleReload();
            w.EnableRaisingEvents = true;
            _watcher = w;
        }
        catch (Exception)
        {
            // Some locations (certain network shares) cannot be watched; F5 still works.
        }
    }

    private void ScheduleReload()
    {
        _reloadTimer.Stop();
        _reloadTimer.Start();
    }

    // ---- status -------------------------------------------------------------------------

    private void UpdateStatus()
    {
        if (_error != null)
        {
            _status = $"このフォルダを開けません: {_error}";
        }
        else
        {
            int count = _list.Items.Count(x => !x.IsParent);
            var selected = _list.SelectedItems;
            _status = $"{count} 個の項目";
            if (selected.Count > 0)
            {
                long bytes = selected.Where(x => !x.IsDirectory).Sum(x => x.Size);
                _status += $"　{selected.Count} 個を選択";
                if (selected.Any(x => !x.IsDirectory)) _status += $"（{Fmt.Size(false, bytes)} バイト）";
            }
        }
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    // ---- IFileWindow ----------------------------------------------------------------------

    public IReadOnlyList<string> GetTargetPaths() => _list.TargetItems.Select(x => x.FullPath).ToList();

    public void SelectAll() => _list.SelectAll();

    // ---- context menus ----------------------------------------------------------------------

    private ContextMenuStrip BuildListMenu()
    {
        var menu = new ContextMenuStrip();
        var open = new ToolStripMenuItem("開く(&O)", null, (_, _) =>
        {
            if (_list.FocusedItem is { } item) ActivateItem(item);
        });
        open.Font = new Font(open.Font, FontStyle.Bold);
        var openNew = new ToolStripMenuItem("新しいウィンドウで開く(&W)", null, (_, _) =>
        {
            foreach (var item in _list.TargetItems.Where(x => x.IsDirectory)) _main.OpenExplorer(item.FullPath);
        });
        var copyFull = new ToolStripMenuItem("フルパスをコピー(&P)", null, (_, _) => _main.CopyPaths(fullPath: true));
        var copyName = new ToolStripMenuItem("ファイル名をコピー(&N)", null, (_, _) => _main.CopyPaths(fullPath: false));
        var reveal = new ToolStripMenuItem("エクスプローラーで表示(&E)", null, (_, _) =>
        {
            if (_list.TargetItems.FirstOrDefault() is { } item) Shell.RevealInExplorer(item.FullPath);
        });
        menu.Items.AddRange(new ToolStripItem[]
        {
            open, openNew, new ToolStripSeparator(), copyFull, copyName, new ToolStripSeparator(), reveal,
        });
        menu.Opening += (_, e) =>
        {
            var targets = _list.TargetItems;
            if (targets.Count == 0)
            {
                e.Cancel = true;
                return;
            }
            openNew.Visible = targets.Any(x => x.IsDirectory);
        };
        return menu;
    }

    private ContextMenuStrip BuildTreeMenu()
    {
        var menu = new ContextMenuStrip();
        string? target = null;
        var openNew = new ToolStripMenuItem("新しいウィンドウで開く(&W)", null, (_, _) =>
        {
            if (target != null) _main.OpenExplorer(target);
        });
        var search = new ToolStripMenuItem("このフォルダから検索(&S)...", null, (_, _) =>
        {
            if (target != null) _main.OpenSearch(target);
        });
        var copyFull = new ToolStripMenuItem("フルパスをコピー(&P)", null, (_, _) =>
        {
            if (target != null) _main.CopyLines(new[] { target }, "フルパス");
        });
        var reveal = new ToolStripMenuItem("エクスプローラーで表示(&E)", null, (_, _) =>
        {
            if (target != null) Shell.RevealInExplorer(target);
        });
        menu.Items.AddRange(new ToolStripItem[] { openNew, search, new ToolStripSeparator(), copyFull, reveal });
        menu.Opening += (_, e) =>
        {
            target = _tree.ContextPath;
            if (target == null) e.Cancel = true;
        };
        menu.Closed += (_, _) => _tree.ClearContextNode();
        return menu;
    }
}
