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
    private readonly RemovalGuard _removalGuard = new();
    private string _path = "";
    private string _status = "";
    private ItemCounts? _counts;
    private string? _error;

    public event EventHandler? StatusChanged;

    public ExplorerChildForm(MainForm main, string path, string? focusName = null, int splitterDistance = 0, SortOrder? sort = null)
    {
        _main = main;
        _sort = sort ?? main.DefaultSort;
        _initialPath = path;
        _initialFocus = focusName;
        _initialSplitter = splitterDistance;
        Text = path;
        ShowIcon = false;

        _tree = new FolderTreeView { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, Font = UiFonts.List };
        _list = new FileListView { Dock = DockStyle.Fill, Font = UiFonts.List, ColumnsPerView = main.ListColumns };
        _split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterWidth = 4 };
        _banners = new Panel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Visible = false };
        _split.Panel1.Controls.Add(_tree);
        _split.Panel2.Controls.Add(_list);
        _split.Panel2.Controls.Add(_banners); // above the list
        Controls.Add(_split);
        _main.OperationsChanged += OnOperationsChanged;

        _tree.FolderSelected += (_, p) =>
        {
            Navigate(p, syncTree: false);
        };
        _tree.ContextMenuStrip = BuildTreeMenu();
        _list.ContextMenuStrip = BuildListMenu();
        _list.ItemActivated += (_, item) => ActivateItem(item);
        _list.NavigateUpRequested += (_, _) => GoUp();
        _list.SelectionChanged += (_, _) => UpdateStatus();
        _list.FilesDropped += (_, e) => _main.RunDrop(e);
        _tree.FilesDropped += (_, e) => _main.RunDrop(e);
        _list.RenameRequested += (_, e) => _main.RunRename(e.Path, e.NewName);
        _tree.RenameRequested += (_, e) => _main.RunRename(e.Path, e.NewName);

        // "Safely Remove Hardware" for the shown folder's drive: let go of the folder, and watch it again if called off.
        _removalGuard.RemovalRequested += (_, _) => StopWatching(keepGuard: true);
        _removalGuard.RemovalCancelled += (_, _) =>
        {
            if (_watcher == null && _path.Length > 0) StartWatching(_path);
        };

        _reloadTimer = new System.Windows.Forms.Timer { Interval = 300 };
        _reloadTimer.Tick += (_, _) =>
        {
            _reloadTimer.Stop();
            bool treeStale = _treeStale;
            _treeStale = false;
            ReloadInBackground(treeStale);
        };
    }

    public string CurrentPath => _path;

    // ---- sorting ---------------------------------------------------------------------------

    private SortOrder _sort;

    /// <summary>The order of this window's list. Changing it re-sorts and keeps the selection.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public SortOrder Sort
    {
        get => _sort;
        set
        {
            if (value == _sort) return;
            _sort = value;
            Reload();
        }
    }

    /// <summary>Menu items to choose the key and the direction; shared by the 表示 menu and the list's menu.</summary>
    public static ToolStripItem[] CreateSortMenuItems(Func<ExplorerChildForm?> target, Action<SortOrder> chosen)
    {
        var keys = Enum.GetValues<SortKey>().Select(key =>
        {
            var item = new ToolStripMenuItem(SortOrder.MenuLabel(key)) { Tag = key };
            item.Click += (_, _) =>
            {
                if (target() is not { } w || w.Sort.Key == key) return;
                // Choosing a key keeps the direction; only 昇順 / 降順 change it.
                var order = w.Sort with { Key = key };
                w.Sort = order;
                chosen(order);
            };
            return (ToolStripItem)item;
        }).ToList();
        var ascending = new ToolStripMenuItem(T("昇順(&A)", "&Ascending")) { Tag = false };
        var descending = new ToolStripMenuItem(T("降順(&D)", "&Descending")) { Tag = true };
        ascending.Click += (_, _) => SetDirection(false);
        descending.Click += (_, _) => SetDirection(true);
        void SetDirection(bool desc)
        {
            if (target() is not { } w) return;
            var order = w.Sort with { Descending = desc };
            w.Sort = order;
            chosen(order);
        }
        keys.Add(new ToolStripSeparator());
        keys.Add(ascending);
        keys.Add(descending);
        return keys.ToArray();
    }

    /// <summary>Puts the check marks on the items made by <see cref="CreateSortMenuItems"/>.</summary>
    public static void UpdateSortMenuItems(ToolStripItemCollection items, ExplorerChildForm? w)
    {
        foreach (var item in items.OfType<ToolStripMenuItem>())
        {
            item.Enabled = w != null;
            if (item.Tag is SortKey key) item.Checked = w?.Sort.Key == key;
            else if (item.Tag is bool descending) item.Checked = w != null && w.Sort.Descending == descending;
        }
    }

    // ---- operations involving this folder ----------------------------------------------------

    private readonly Panel _banners;

    private void OnOperationsChanged(object? sender, EventArgs e) => RefreshOperations();

    /// <summary>Shows or hides the banners after 表示 → 進み具合の帯 changed.</summary>
    public void ApplyBannerMode() => RefreshOperations();

    /// <summary>
    /// Shows a banner for each copy, move or delete whose source or destination is this folder
    /// (as 表示 → 進み具合の帯 says), and puts the progress of a running one in the window title.
    /// </summary>
    private void RefreshOperations()
    {
        var mode = _main.OperationBanners;
        var ops = _path.Length == 0 ? new List<RunningOperation>() : _main.Operations
            .Where(o => o.Involves(_path) && mode switch
            {
                BannerMode.Never => false,
                BannerMode.LongOnly => o.WindowsShown,
                _ => true,
            })
            .ToList();
        _banners.SuspendLayout();
        foreach (var banner in _banners.Controls.OfType<OperationBanner>().ToList())
        {
            if (!ops.Contains(banner.Operation))
            {
                _banners.Controls.Remove(banner);
                banner.Dispose();
            }
        }
        foreach (var op in ops)
        {
            var banner = _banners.Controls.OfType<OperationBanner>().FirstOrDefault(b => b.Operation == op);
            if (banner == null)
            {
                banner = new OperationBanner(op);
                _banners.Controls.Add(banner);
            }
            banner.UpdateView();
        }
        _banners.Visible = ops.Count > 0;
        _banners.ResumeLayout();
        UpdateTitle();
    }

    private void UpdateTitle()
    {
        var running = _main.Operations.FirstOrDefault(o => o.IsActive && o.Involves(_path));
        Text = running == null ? _path : $"{_path}({running.TitleSuffix})";
    }

    public int SplitterDistance => _split.SplitterDistance;

    public string SearchOrigin => _tree.SelectedPath ?? _path;

    public string StatusText => _status;
    public ItemCounts? Counts => _counts;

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
        _tree.LoadRoots(_main.NetworkComputers);
        _tree.ServerError += (_, e) => _main.ShowMessage(T($"{e.Server} に接続できません: {e.Message}", $"Cannot connect to {e.Server}: {e.Message}"));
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
        _main.OperationsChanged -= OnOperationsChanged;
        _watcher?.Dispose();
        _removalGuard.Dispose();
        _reloadTimer.Dispose();
        base.OnFormClosed(e);
    }

    // ---- navigation -------------------------------------------------------------------

    private static string ExistingAncestor(string path)
    {
        try
        {
            // Walk up by text, so a folder name ending with "." or a space is kept as it is.
            for (string? p = PathUtil.TrimServer(PathUtil.ToFullPath(path)); p != null; p = PathUtil.ParentOf(p))
            {
                // A computer's shares are read later, off the UI thread (with an error shown if it does not answer).
                if (Network.IsServerPath(p)) return p;
                if (Network.IsUnc(p))
                {
                    // A computer that is off would keep TuckIn waiting here; give up on it after a few seconds.
                    bool? exists = Network.ExistsWithin(p, TimeSpan.FromSeconds(3));
                    if (exists == null) return Network.ServerOf(p)!;
                    if (exists == true) return p;
                    continue;
                }
                if (Directory.Exists(PathUtil.ForIo(p))) return p;
            }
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
            full = PathUtil.TrimServer(PathUtil.ToFullPath(path));
        }
        catch (Exception)
        {
            return;
        }

        _generation++;
        _readNumber++;
        _loadingShares = false;
        _path = full;
        List<FileEntry>? entries = null;
        if (Network.IsServerPath(full))
        {
            // A computer: its shares are listed when the network answers. Nothing can be dropped here.
            _list.FolderPath = null;
            _list.SetItems(new List<FileEntry>(), null, null);
            LoadShares(full, focusName, null, signIn: true);
        }
        else
        {
            _list.FolderPath = full;
            entries = ReadEntries(full);
            // A share that refuses access: let Windows ask for a user name and password, then read it again.
            if (_signInNeeded && Network.ShareRootOf(full) is { } share)
            {
                if (Network.Connect(this, share, out string? error)) entries = ReadEntries(full);
                else if (error != null) _error = error;
            }
            _list.SetItems(entries, focusName, null);
        }
        if (syncTree) _tree.SelectPath(full);
        // The tree may have read this folder's subfolders before another app changed them.
        if (entries != null && _error == null) _tree.RefreshFolder(full, entries);
        StartWatching(full);
        UpdateStatus();
        RefreshOperations(); // also sets the title
    }

    private int _generation;      // goes up with every navigation, so a late answer for an earlier folder is dropped
    private bool _loadingShares;  // waiting for a computer's list of shares
    private bool _signInNeeded;   // the last read was refused in a way a sign-in may cure

    /// <summary>A computer is shown rather than a folder: no new folders, pasting, renaming or deleting here.</summary>
    private bool AtServer => Network.IsServerPath(_path);

    /// <summary>Lists the shares of <paramref name="server"/> off the UI thread.</summary>
    private async void LoadShares(string server, string? focusName, IReadOnlyList<string>? select, bool signIn)
    {
        int generation = ++_generation;
        _loadingShares = true;
        _error = null;
        UpdateStatus();
        var shares = await Task.Run(() => Network.ListShares(server));
        string? signInError = null;
        if (!shares.Ok && signIn && Network.NeedsSignIn(shares.Error) && !IsDisposed && generation == _generation)
        {
            if (Network.Connect(this, server + @"\IPC$", out signInError)) shares = await Task.Run(() => Network.ListShares(server));
        }
        if (IsDisposed || generation != _generation) return;

        _loadingShares = false;
        _error = shares.Ok ? null : signInError ?? Network.Message(shares.Error);
        var entries = shares.Names.Select(name => new FileEntry(name, server + @"\" + name, true, 0, default, FileAttributes.Directory)).ToList();
        entries.Sort(_sort.Compare);
        _list.SetItems(entries, focusName, select);
        if (shares.Ok) _tree.ApplyShares(server, shares.Names);
        UpdateStatus();
    }

    private int _readNumber;      // goes up with every reading of a folder, so an older one never replaces a newer one
    private int _backgroundRead;  // the number of the reading now running in the background
    private bool _readAgain;      // the folder changed while it was being read

    /// <summary>
    /// Like <see cref="Reload"/>, after another app changed the folder: it is read off the UI thread, since that
    /// takes a while for a big shared folder and others may change it at any time, such as while the user scrolls.
    /// With <paramref name="syncTree"/> the tree's "+" and children follow (folders were made, removed or renamed).
    /// </summary>
    private async void ReloadInBackground(bool syncTree)
    {
        if (_path.Length == 0) return;
        if (AtServer)
        {
            Reload();
            return;
        }
        if (_backgroundRead != 0 && _backgroundRead == _readNumber)
        {
            _treeStale |= syncTree;
            _readAgain = true;
            return;
        }
        string path = _path;
        var sort = _sort;
        int number = _backgroundRead = ++_readNumber;
        _readAgain = false;
        var read = await Task.Run(() => Directory.Exists(PathUtil.ForIo(path)) ? ReadFolder(path, sort) : null);
        if (IsDisposed) return;
        if (number != _readNumber)
        {
            // Read again meanwhile (the list is newer than this), or another folder is shown.
            if ((syncTree || _treeStale) && path == _path) SyncTreeWithList();
            return;
        }
        _backgroundRead = 0;
        if (read == null)
        {
            LeaveMissingFolder();
            return;
        }
        ShowReloaded(Accept(read));
        if (syncTree) SyncTreeWithList();
        if (_readAgain) ScheduleReload();
    }

    /// <summary>Re-reads the current folder keeping the selection, focus and scroll position.</summary>
    public void Reload()
    {
        if (_path.Length == 0) return;
        if (AtServer)
        {
            LoadShares(_path, _list.FocusedItem?.Name, _list.SelectedItems.Select(x => x.Name).ToList(), signIn: false);
            return;
        }
        if (!Directory.Exists(PathUtil.ForIo(_path)))
        {
            LeaveMissingFolder();
            return;
        }
        ShowReloaded(ReadEntries(_path));
    }

    /// <summary>Shows a new reading of the same folder, keeping the selection, focus and scroll position.</summary>
    private void ShowReloaded(List<FileEntry> entries)
    {
        var selected = _list.SelectedItems.Select(x => x.Name).ToList();
        // ".." is never in SelectedItems; keep it highlighted when it was.
        if (_list.FocusedItem is { IsParent: true } && _list.FocusedIsSelected) selected.Add("..");
        string? focus = _list.FocusedItem?.Name;
        _list.SetItems(entries, focus, selected);
        UpdateStatus();
    }

    /// <summary>Re-reads the folder and selects <paramref name="names"/> (for example items just pasted).</summary>
    public void ReloadAndSelect(IReadOnlyList<string> names)
    {
        if (_path.Length == 0 || AtServer || !Directory.Exists(PathUtil.ForIo(_path))) return;
        _reloadTimer.Stop();
        _list.SetItems(ReadEntries(_path), names.FirstOrDefault(), names);
        UpdateStatus();
    }

    /// <summary>
    /// Called after TuckIn changed <paramref name="folders"/>: updates the tree, re-reads the list,
    /// and selects <paramref name="selectNames"/> when this window shows <paramref name="selectIn"/>.
    /// </summary>
    public void NotifyChanged(IEnumerable<string> folders, string? selectIn = null, IReadOnlyList<string>? selectNames = null)
    {
        foreach (var folder in folders.Distinct(StringComparer.OrdinalIgnoreCase)) _tree.RefreshFolder(folder);
        if (selectIn != null && selectNames is { Count: > 0 } && PathUtil.SamePath(_path, selectIn)) ReloadAndSelect(selectNames);
        else Reload();
    }

    /// <summary>Follows a renamed or moved folder when this window shows it or something inside it.</summary>
    public void NotifyRenamed(string oldPath, string newPath)
    {
        string old = Path.TrimEndingDirectorySeparator(oldPath);
        if (!PathUtil.IsSameOrUnder(_path, old)) return;
        // The tree must know the new place before it is selected there.
        _tree.RefreshFolder(Path.GetDirectoryName(old) ?? "");
        _tree.RefreshFolder(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(newPath)) ?? "");
        Navigate(newPath + _path[old.Length..], _list.FocusedItem?.Name);
    }

    // ---- delete / rename / new folder --------------------------------------------------------

    private bool TreeHasFocus => _tree.ContainsFocus;

    private static bool IsDriveRoot(string path) => Path.GetPathRoot(path) is { } root && PathUtil.SamePath(root, path);

    /// <summary>Deletes what has focus: the selected tree folder, or the selected list items.</summary>
    public void DeleteSelected(bool permanent)
    {
        if (TreeHasFocus)
        {
            if (_tree.SelectedPath is { } folder && !IsDriveRoot(folder) && !PathUtil.SamePath(folder, FolderTreeView.HomePath))
                _main.RunDelete(new[] { folder }, permanent);
            return;
        }
        if (AtServer)
        {
            System.Media.SystemSounds.Beep.Play(); // shares are not deleted from here
            return;
        }
        var paths = GetTargetPaths();
        if (paths.Count > 0) _main.RunDelete(paths, permanent);
    }

    public void BeginRename()
    {
        if (TreeHasFocus) _tree.BeginRename();
        else if (AtServer) System.Media.SystemSounds.Beep.Play(); // shares are not renamed from here
        else _list.BeginRename();
    }

    /// <summary>
    /// Creates "新しいフォルダー" (Windows' own default name, numbered if taken) and starts editing its name.
    /// With <paramref name="inTree"/> the folder is made under <paramref name="parent"/> and edited in the tree.
    /// </summary>
    public void CreateNewFolder(string? parent = null, bool inTree = false)
    {
        string folder = parent ?? _path;
        if (Network.IsServerPath(folder))
        {
            System.Media.SystemSounds.Beep.Play(); // a computer holds shares, not folders
            return;
        }
        string name = UniqueName(folder, T("新しいフォルダー", "New folder"));
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, name));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, T($"フォルダを作成できませんでした。\n{folder}\n\n{ex.Message}", $"Could not create the folder.\n{folder}\n\n{ex.Message}"), "TuckIn",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _main.NotifyChanged(new[] { folder }, folder, new[] { name });
        if (inTree)
        {
            _tree.ExpandTo(folder);
            _tree.BeginRename(Path.Combine(folder, name));
        }
        else if (PathUtil.SamePath(folder, _path))
        {
            _list.Focus();
            _list.BeginRename();
        }
    }

    private static string UniqueName(string folder, string name)
    {
        string candidate = name;
        for (int i = 2; Directory.Exists(Path.Combine(folder, candidate)) || File.Exists(Path.Combine(folder, candidate)); i++)
            candidate = $"{name} ({i})";
        return candidate;
    }

    /// <summary>Shows or hides hidden items in the tree and the list after the setting changed.</summary>
    public void ApplyVisibility()
    {
        _tree.RefreshAll();
        // A hidden folder being shown stays shown (as in Explorer); the tree then marks its nearest shown ancestor.
        _tree.SelectPath(_path);
        Reload();
        SyncTreeWithList();
    }

    public void RefreshContents()
    {
        _tree.RefreshSelected();
        Reload();
        SyncTreeWithList();
    }

    /// <summary>Gives the tree's node for the folder shown the subfolders the list has just read.</summary>
    private void SyncTreeWithList()
    {
        if (_path.Length > 0 && !AtServer && _error == null) _tree.RefreshFolder(_path, _list.Items);
    }

    /// <summary>What was read from a folder; Error says why it could not be read (completely).</summary>
    private sealed record FolderContents(List<FileEntry> Entries, string? Error, bool SignInNeeded);

    private List<FileEntry> ReadEntries(string path)
    {
        _readNumber++;
        return Accept(ReadFolder(path, _sort));
    }

    private List<FileEntry> Accept(FolderContents contents)
    {
        _error = contents.Error;
        _signInNeeded = contents.SignInNeeded;
        return contents.Entries;
    }

    /// <summary>Reads and sorts a folder. Runs on any thread.</summary>
    private static FolderContents ReadFolder(string path, SortOrder sort)
    {
        var list = new List<FileEntry>();
        var dir = new DirectoryInfo(PathUtil.ForIo(path));
        string? error = null;
        bool signInNeeded = false;
        try
        {
            foreach (var info in dir.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0 }))
            {
                if (Visibility.Current.IsShown(info.Attributes)) list.Add(FileEntry.FromInfo(info));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            error = ex.Message;
            signInNeeded = Network.IsUnc(path) && Network.NeedsSignIn(ex);
        }
        list.Sort(sort.Compare);
        if (PathUtil.ParentOf(path) is { } parent)
        {
            DateTime time;
            try { time = dir.LastWriteTime; } catch { time = default; }
            list.Insert(0, FileEntry.CreateParent(parent, time));
        }
        return new FolderContents(list, error, signInNeeded);
    }

    public void FocusList() => _list.Focus();

    public void GoUp()
    {
        if (PathUtil.ParentOf(_path) is { } parent) Navigate(parent, PathUtil.LastName(_path));
    }

    /// <summary>
    /// 表示 → ドライブの一番上へ: the folder's top in the tree, with the folder the way led through selected, as
    /// going up does. That is the drive (C:\), or on the network the computer (\\NAME, listing its shares),
    /// just as drives and computers are the top of the tree. Beeps when already there.
    /// </summary>
    public void GoToRoot()
    {
        string? root = AtServer ? null : Network.IsUnc(_path) ? Network.ServerOf(_path) : Path.GetPathRoot(_path);
        if (string.IsNullOrEmpty(root) || PathUtil.SamePath(root, _path))
        {
            System.Media.SystemSounds.Beep.Play();
            return;
        }
        string first = _path[root.Length..].TrimStart('\\').Split('\\')[0];
        Navigate(root, first);
    }

    private void ActivateItem(FileEntry item)
    {
        if (item.IsParent) GoUp();
        else if (item.IsDirectory) Navigate(item.FullPath);
        else Shell.Open(item.FullPath, this);
    }

    // ---- file system watching -----------------------------------------------------------

    /// <summary>Stops watching the folder; with <paramref name="keepGuard"/>, Windows still says if a removal is called off.</summary>
    private void StopWatching(bool keepGuard = false)
    {
        if (!keepGuard) _removalGuard.Stop();
        _watcher?.Dispose();
        _watcher = null;
        _reloadTimer.Stop();
        _treeStale = false;
    }

    private void StartWatching(string path)
    {
        StopWatching();
        if (_error != null || Network.IsServerPath(path)) return;
        try
        {
            var w = new FileSystemWatcher(PathUtil.ForIo(path))
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size |
                               NotifyFilters.LastWrite | NotifyFilters.Attributes,
                SynchronizingObject = this,
            };
            // A file being written only changes the list; an item coming, going or renamed may be a folder.
            w.Changed += (_, _) => ScheduleReload();
            w.Created += (_, _) => ScheduleReload(tree: true);
            w.Deleted += (_, _) => ScheduleReload(tree: true);
            w.Renamed += (_, _) => ScheduleReload(tree: true);
            w.Error += (_, _) => ScheduleReload(tree: true);
            w.EnableRaisingEvents = true;
            _watcher = w;
            _removalGuard.Watch(path);
        }
        catch (Exception)
        {
            // Some locations (certain network shares) cannot be watched; F5 still works.
        }
    }

    private bool _treeStale; // the tree's children of the folder shown must be read again with the list

    private void ScheduleReload(bool tree = false)
    {
        if (tree) _treeStale = true;
        _reloadTimer.Stop();
        _reloadTimer.Start();
    }

    // ---- status -------------------------------------------------------------------------

    private void UpdateStatus()
    {
        if (_loadingShares)
        {
            _counts = null;
            _status = T($"{_path} に接続しています…", $"Connecting to {_path}…");
        }
        else if (_error != null)
        {
            _counts = null;
            _status = AtServer
                ? T($"{_path} に接続できません: {_error}", $"Cannot connect to {_path}: {_error}")
                : T($"このフォルダを開けません: {_error}", $"Cannot open this folder: {_error}");
        }
        else
        {
            var selected = _list.SelectedItems;
            _status = "";
            if (selected.Count > 0)
            {
                var files = selected.Where(x => !x.IsDirectory).ToList();
                _counts = new ItemCounts(selected.Count - files.Count, files.Count, Selected: true);
                _status = Fmt.FilesTotal(_counts.Value, files.Sum(x => x.Size));
            }
            else
            {
                int folders = 0, all = 0;
                long bytes = 0;
                foreach (var x in _list.Items)
                {
                    if (x.IsParent) continue;
                    all++;
                    if (x.IsDirectory) folders++;
                    else bytes += x.Size;
                }
                _counts = new ItemCounts(folders, all - folders, Selected: false);
                _status = Fmt.FilesTotal(_counts.Value, bytes);
            }
            if (_status.Length > 0) _status += Fmt.Gap;
            _status += T($"並び順: {_sort.Label}", $"Sorted by {_sort.Label}");
        }
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    // ---- IFileWindow ----------------------------------------------------------------------

    public IReadOnlyList<string> GetTargetPaths() => _list.SelectedItems.Select(x => x.FullPath).ToList();

    /// <summary>
    /// Selects everything in the list and moves the focus there, so that Delete, F2 and the like act on
    /// what is now highlighted and not on the folder selected in the tree (which is the folder shown).
    /// </summary>
    public void SelectAll()
    {
        _list.Focus();
        _list.SelectAll();
    }

    public void SelectNone() => _list.SelectNone();

    // ---- context menus ----------------------------------------------------------------------

    private ContextMenuStrip BuildListMenu()
    {
        var menu = new ContextMenuStrip();
        var open = new ToolStripMenuItem(T("開く(&O)", "&Open"), null, (_, _) =>
        {
            if (_list.FocusedItem is { } item) ActivateItem(item);
        });
        open.Font = new Font(open.Font, FontStyle.Bold);
        var openNew = new ToolStripMenuItem(T("新しいウィンドウで開く(&W)", "Open in New &Window"), null, (_, _) =>
        {
            foreach (var item in _list.SelectedItems.Where(x => x.IsDirectory)) _main.OpenExplorer(item.FullPath);
        });
        var cut = new ToolStripMenuItem(T("切り取り(&T)", "Cu&t"), null, (_, _) => _main.CopyFilesToClipboard(cut: true));
        var copy = new ToolStripMenuItem(T("コピー(&C)", "&Copy"), null, (_, _) => _main.CopyFilesToClipboard(cut: false));
        // On a single folder item, paste goes into that folder (like Explorer); on empty space, into this folder.
        string? pasteTarget = null;
        var paste = new ToolStripMenuItem(T("貼り付け(&P)", "&Paste"), null, (_, _) => _main.Paste(pasteTarget));
        var copyFull = new ToolStripMenuItem(T("フルパスをコピー(&F)", "Copy &Full Paths"), null, (_, _) => _main.CopyPaths(fullPath: true));
        var copyName = new ToolStripMenuItem(T("ファイル名をコピー(&N)", "Copy File &Names"), null, (_, _) => _main.CopyPaths(fullPath: false));
        var reveal = new ToolStripMenuItem(T("エクスプローラーで表示(&E)", "Show in &Explorer"), null, (_, _) =>
        {
            if (_list.SelectedItems.FirstOrDefault() is { } item) Shell.RevealInExplorer(item.FullPath);
        });
        var refresh = new ToolStripMenuItem(T("最新の情報に更新(&R)", "&Refresh"), null, (_, _) => RefreshContents());
        var sort = new ToolStripMenuItem(T("並べ替え(&O)", "S&ort By"));
        sort.DropDownItems.AddRange(CreateSortMenuItems(() => this, order => _main.RememberSort(order)));
        sort.DropDownOpening += (_, _) => UpdateSortMenuItems(sort.DropDownItems, this);
        var (showHidden, showProtected) = _main.CreateVisibilityMenuItems();
        // Started after the menu has closed, so closing it does not take the focus from the edit box.
        var rename = new ToolStripMenuItem(T("名前の変更(&M)", "Rena&me"), null, (_, _) => BeginInvoke(_list.BeginRename));
        var delete = new ToolStripMenuItem(T("削除(&D)", "&Delete"), null, (_, _) => DeleteSelected(permanent: false));
        var newFolder = new ToolStripMenuItem(T("新しいフォルダを作成(&W)", "Ne&w Folder"), null, (_, _) => BeginInvoke(() => CreateNewFolder()));
        // A single folder item registers that folder; empty space registers the folder being shown.
        string? favoriteTarget = null;
        var favorite = new ToolStripMenuItem(T("よく使うフォルダに登録(&B)", "Add to Fa&vorites"), null, (_, _) => _main.AddFavorite(favoriteTarget));
        var sepOpen = new ToolStripSeparator();
        var sepPaths = new ToolStripSeparator();
        var sepEdit = new ToolStripSeparator();
        var sepReveal = new ToolStripSeparator();
        var sepView = new ToolStripSeparator();
        var cmd = new ToolStripMenuItem(Terminal.MenuText(TerminalKind.CommandPrompt, 'E'), null, (_, _) => Terminal.Open(TerminalKind.CommandPrompt, _path, this));
        var powerShell = new ToolStripMenuItem(Terminal.MenuText(TerminalKind.PowerShell, 'L'), null, (_, _) => Terminal.Open(TerminalKind.PowerShell, _path, this));
        var sepTerminal = new ToolStripSeparator();
        menu.Items.AddRange(new ToolStripItem[]
        {
            open, openNew, sepOpen, cut, copy, paste, sepPaths, copyFull, copyName, sepEdit, rename, delete, newFolder,
            sepReveal, favorite, reveal, sort, refresh, sepTerminal, cmd, powerShell, sepView, showHidden, showProtected,
        });
        var itemCommands = new ToolStripItem[] { open, openNew, sepOpen, cut, copy, sepPaths, copyFull, copyName, rename, delete, sepReveal, reveal };
        bool ownMenuForItems = false; // set when Windows' menu could not be made for the items
        menu.Opening += (_, e) =>
        {
            var targets = _list.SelectedItems;
            bool onItem = _list.ContextOnItem && targets.Count > 0;
            if (onItem && !ownMenuForItems)
            {
                // Items get File Explorer's menu, with TuckIn's own commands above it.
                e.Cancel = true;
                var point = _list.ContextMenuPoint;
                BeginInvoke(() =>
                {
                    if (ShowShellMenu(targets, point)) return;
                    ownMenuForItems = true;
                    menu.Show(point);
                });
                return;
            }
            ownMenuForItems = false;
            foreach (var item in itemCommands) item.Visible = onItem;
            refresh.Visible = newFolder.Visible = sort.Visible = sepView.Visible = showHidden.Visible = showProtected.Visible = !onItem;
            sepTerminal.Visible = cmd.Visible = powerShell.Visible = !onItem;
            if (AtServer)
            {
                // A computer's shares: open and copy them, but not cut, rename or delete; nothing is made here.
                cut.Visible = rename.Visible = delete.Visible = newFolder.Visible = false;
                sepTerminal.Visible = cmd.Visible = powerShell.Visible = false;
            }
            MainForm.UpdateVisibilityMenuItems(showHidden, showProtected);
            rename.Enabled = targets.Count == 1;
            openNew.Visible = onItem && targets.Any(x => x.IsDirectory);
            favoriteTarget = !onItem ? _path : targets.Count == 1 && targets[0].IsDirectory ? targets[0].FullPath : null;
            favorite.Visible = favoriteTarget != null;
            favorite.Text = onItem ? T("よく使うフォルダに登録(&B)", "Add to Fa&vorites") : T("このフォルダをよく使うフォルダに登録(&B)", "Add This Folder to Fa&vorites");

            pasteTarget = onItem && targets.Count == 1 && targets[0].IsDirectory ? targets[0].FullPath : _path;
            paste.Enabled = FileClipboard.HasFiles();
            paste.Text = onItem && pasteTarget != _path ? T("このフォルダに貼り付け(&P)", "&Paste into This Folder") : T("貼り付け(&P)", "&Paste");
            paste.Visible = !onItem || pasteTarget != _path;
            if (AtServer && !onItem) paste.Visible = false;
        };
        return menu;
    }

    /// <summary>File Explorer's menu for list items, with TuckIn's commands above it.</summary>
    private bool ShowShellMenu(List<FileEntry> targets, Point point)
    {
        var paths = targets.Select(x => x.FullPath).ToList();
        var own = new List<OwnMenuItem?>();
        if (targets.Any(x => x.IsDirectory))
            own.Add(new(T("新しいウィンドウで開く(&W)", "Open in New &Window"), () =>
            {
                foreach (var item in targets.Where(x => x.IsDirectory)) _main.OpenExplorer(item.FullPath);
            }));
        own.Add(new(T("フルパスをコピー(&F)", "Copy &Full Paths"), () => _main.CopyLines(paths, fullPaths: true)));
        own.Add(new(T("ファイル名をコピー(&L)", "Copy Fi&le Names"), () => _main.CopyLines(targets.Select(x => x.Name).ToList(), fullPaths: false)));
        if (targets.Count == 1 && targets[0].IsDirectory)
            own.Add(new(T("よく使うフォルダに登録(&B)", "Add to F&avorites"), () => _main.AddFavorite(paths[0])));
        own.Add(new(T("エクスプローラーで表示(&X)", "Show in E&xplorer"), () => Shell.RevealInExplorer(paths[0])));
        own.Add(null);
        return ShellContextMenu.Show(_list, paths, point, own, verb =>
        {
            switch (verb)
            {
                case "open" or "explore" when targets.All(x => x.IsDirectory):
                    // Folders open in TuckIn, not in File Explorer.
                    if (targets.Count == 1) Navigate(paths[0]);
                    else foreach (var p in paths) _main.OpenExplorer(p);
                    return true;
                case "rename":
                    BeginInvoke(BeginRename);
                    return true;
                case "delete":
                    _main.RunDelete(paths, permanent: (ModifierKeys & Keys.Shift) != 0);
                    return true;
                case "cut" or "copy":
                    _main.SetClipboardFiles(paths, cut: verb == "cut");
                    return true;
                case "paste" when targets.Count == 1 && targets[0].IsDirectory:
                    _main.Paste(paths[0]);
                    return true;
                default:
                    return false;
            }
        });
    }

    /// <summary>File Explorer's menu for a folder in the tree, with TuckIn's commands above it.</summary>
    private bool ShowTreeShellMenu(string folder, Point point)
    {
        // Drives and the home folder cannot be cut, copied, renamed or deleted from here.
        bool fixedRoot = IsDriveRoot(folder) || PathUtil.SamePath(folder, FolderTreeView.HomePath);
        var own = new List<OwnMenuItem?>
        {
            new(T("新しいウィンドウで開く(&W)", "Open in New &Window"), () => _main.OpenExplorer(folder)),
            new(T("このフォルダから検索(&A)...", "Se&arch from This Folder..."), () => _main.OpenSearch(folder)),
            new(T("フルパスをコピー(&F)", "Copy &Full Path"), () => _main.CopyLines(new[] { folder }, fullPaths: true)),
            new(T("新しいフォルダを作成(&K)", "Ma&ke a New Folder"), () => CreateNewFolder(folder, inTree: true)),
            new(T("よく使うフォルダに登録(&B)", "Add to F&avorites"), () => _main.AddFavorite(folder)),
            new(T("エクスプローラーで表示(&X)", "Show in E&xplorer"), () => Shell.RevealInExplorer(folder)),
            new(Terminal.MenuText(TerminalKind.CommandPrompt, 'E'), () => Terminal.Open(TerminalKind.CommandPrompt, folder, this)),
            new(Terminal.MenuText(TerminalKind.PowerShell, 'L'), () => Terminal.Open(TerminalKind.PowerShell, folder, this)),
            null,
            new(CollapseTreeText, CollapseTree),
            null,
        };
        return ShellContextMenu.Show(_tree, new[] { folder }, point, own, verb =>
        {
            switch (verb)
            {
                case "open" or "explore":
                    Navigate(folder);
                    return true;
                case "rename":
                    if (!fixedRoot) BeginInvoke(() => _tree.BeginRename(folder));
                    return true;
                case "delete":
                    if (!fixedRoot) _main.RunDelete(new[] { folder }, permanent: (ModifierKeys & Keys.Shift) != 0);
                    return true;
                case "cut" or "copy":
                    if (!fixedRoot) _main.SetClipboardFiles(new[] { folder }, cut: verb == "cut");
                    return true;
                case "paste":
                    _main.Paste(folder);
                    return true;
                default:
                    return false;
            }
        }, canRename: !fixedRoot);
    }

    /// <summary>The menu for a network computer in the tree.</summary>
    private void ShowServerMenu(string server, Point point)
    {
        var menu = new ContextMenuStrip();
        var open = new ToolStripMenuItem(T("開く(&O)", "&Open"), null, (_, _) => Navigate(server));
        open.Font = new Font(open.Font, FontStyle.Bold);
        menu.Items.AddRange(new ToolStripItem[]
        {
            open,
            new ToolStripMenuItem(T("新しいウィンドウで開く(&W)", "Open in New &Window"), null, (_, _) => _main.OpenExplorer(server)),
            new ToolStripMenuItem(T("最新の情報に更新(&R)", "&Refresh"), null, (_, _) =>
            {
                _tree.RefreshFolder(server);
                if (string.Equals(_path, server, StringComparison.OrdinalIgnoreCase)) Reload();
            }),
            new ToolStripMenuItem(T("フルパスをコピー(&F)", "Copy &Full Path"), null, (_, _) => _main.CopyLines(new[] { server }, fullPaths: true)),
            new ToolStripSeparator(),
            new ToolStripMenuItem(T("ツリーから外す(&V)", "Remo&ve from the Tree"), null, (_, _) => _main.RemoveNetworkComputer(server)),
            new ToolStripSeparator(),
            new ToolStripMenuItem(CollapseTreeText, null, (_, _) => CollapseTree()),
        });
        menu.Closed += (_, _) =>
        {
            _tree.ClearContextNode();
            BeginInvoke(menu.Dispose);
        };
        menu.Show(point);
    }

    public void UpdateComputers(IReadOnlyList<string> computers) => _tree.SetComputers(computers);

    /// <summary>
    /// A drive (or a card in a reader) came or went: the tree's drives follow, and if the shown folder is on one of
    /// the <paramref name="changed"/> drives, it is read again, or left if it has gone.
    /// </summary>
    public void UpdateDrives(IReadOnlyList<FolderTreeView.DriveRoot> drives, IReadOnlyCollection<char> changed)
    {
        _tree.UpdateDrives(drives, changed);
        if (DriveChanges.LetterOf(_path) is not { } letter || !changed.Contains(letter)) return;
        if (!Directory.Exists(PathUtil.ForIo(_path)))
        {
            LeaveMissingFolder();
            return;
        }
        // Still there (a card came in while its reader was shown, for example): read it again.
        _tree.SelectPath(_path);
        Reload();
        if (_watcher == null) StartWatching(_path);
    }

    /// <summary>
    /// Shows the nearest folder above the shown one that still exists. When the whole drive has gone
    /// (a USB drive was removed), that is the home folder, and the status bar says why.
    /// </summary>
    private void LeaveMissingFolder()
    {
        if (DriveChanges.LetterOf(_path) is { } letter && !Directory.Exists($"{letter}:\\"))
            _main.ShowMessage(T($"{letter}: が取り外されました", $"{letter}: was removed"));
        Navigate(ExistingAncestor(_path));
    }

    /// <summary>表示 → ツリーをすべて折りたたむ: only the way down to the folder shown stays open.</summary>
    public void CollapseTree() => _tree.CollapseAllButSelected();

    /// <summary>For the tree's right-click menus; H is not used by Windows' own items there.</summary>
    private static string CollapseTreeText => T("ツリーをすべて折りたたむ(&H)", "Collapse t&he Tree");

    private ContextMenuStrip BuildTreeMenu()
    {
        var menu = new ContextMenuStrip();
        string? target = null;
        var openNew = new ToolStripMenuItem(T("新しいウィンドウで開く(&W)", "Open in New &Window"), null, (_, _) =>
        {
            if (target != null) _main.OpenExplorer(target);
        });
        var search = new ToolStripMenuItem(T("このフォルダから検索(&S)...", "&Search from This Folder..."), null, (_, _) =>
        {
            if (target != null) _main.OpenSearch(target);
        });
        var cut = new ToolStripMenuItem(T("切り取り(&T)", "Cu&t"), null, (_, _) =>
        {
            if (target != null) _main.SetClipboardFiles(new[] { target }, cut: true);
        });
        var copy = new ToolStripMenuItem(T("コピー(&C)", "&Copy"), null, (_, _) =>
        {
            if (target != null) _main.SetClipboardFiles(new[] { target }, cut: false);
        });
        var paste = new ToolStripMenuItem(T("このフォルダに貼り付け(&P)", "&Paste into This Folder"), null, (_, _) =>
        {
            if (target != null) _main.Paste(target);
        });
        var copyFull = new ToolStripMenuItem(T("フルパスをコピー(&F)", "Copy &Full Paths"), null, (_, _) =>
        {
            if (target != null) _main.CopyLines(new[] { target }, fullPaths: true);
        });
        var reveal = new ToolStripMenuItem(T("エクスプローラーで表示(&E)", "Show in &Explorer"), null, (_, _) =>
        {
            if (target != null) Shell.RevealInExplorer(target);
        });
        var newFolder = new ToolStripMenuItem(T("新しいフォルダを作成(&N)", "&New Folder"), null, (_, _) =>
        {
            if (target is { } t) BeginInvoke(() => CreateNewFolder(t, inTree: true));
        });
        var rename = new ToolStripMenuItem(T("名前の変更(&M)", "Rena&me"), null, (_, _) =>
        {
            if (target is { } t) BeginInvoke(() => _tree.BeginRename(t));
        });
        var delete = new ToolStripMenuItem(T("削除(&D)", "&Delete"), null, (_, _) =>
        {
            if (target != null) _main.RunDelete(new[] { target }, permanent: false);
        });
        var favorite = new ToolStripMenuItem(T("よく使うフォルダに登録(&B)", "Add to Fa&vorites"), null, (_, _) => _main.AddFavorite(target));
        var cmd = new ToolStripMenuItem(Terminal.MenuText(TerminalKind.CommandPrompt, 'O'), null, (_, _) =>
        {
            if (target != null) Terminal.Open(TerminalKind.CommandPrompt, target, this);
        });
        var powerShell = new ToolStripMenuItem(Terminal.MenuText(TerminalKind.PowerShell, 'L'), null, (_, _) =>
        {
            if (target != null) Terminal.Open(TerminalKind.PowerShell, target, this);
        });
        menu.Items.AddRange(new ToolStripItem[]
        {
            openNew, search, new ToolStripSeparator(), cut, copy, paste, new ToolStripSeparator(), copyFull,
            new ToolStripSeparator(), newFolder, rename, delete, new ToolStripSeparator(), favorite, reveal, cmd, powerShell,
            new ToolStripSeparator(), new ToolStripMenuItem(CollapseTreeText, null, (_, _) => CollapseTree()),
        });
        bool ownMenu = false; // set when Windows' menu could not be made for the folder
        menu.Opening += (_, e) =>
        {
            target = _tree.ContextPath;
            if (target == null)
            {
                e.Cancel = true;
                return;
            }
            if (Network.IsServerPath(target))
            {
                // A network computer gets TuckIn's own short menu (File Explorer's would ask the network first).
                e.Cancel = true;
                string server = target;
                var at = _tree.ContextMenuPoint;
                BeginInvoke(() => ShowServerMenu(server, at));
                return;
            }
            if (!ownMenu)
            {
                // Folders get File Explorer's menu, with TuckIn's own commands above it.
                e.Cancel = true;
                string folder = target;
                var point = _tree.ContextMenuPoint;
                BeginInvoke(() =>
                {
                    bool shown = ShowTreeShellMenu(folder, point);
                    if (!shown)
                    {
                        ownMenu = true;
                        menu.Show(point);
                    }
                    else
                    {
                        _tree.ClearContextNode();
                    }
                });
                return;
            }
            ownMenu = false;
            // Drives and the home folder cannot be cut, copied, renamed or deleted from here.
            bool fixedRoot = IsDriveRoot(target) || PathUtil.SamePath(target, FolderTreeView.HomePath);
            cut.Enabled = copy.Enabled = rename.Enabled = delete.Enabled = !fixedRoot;
            paste.Enabled = FileClipboard.HasFiles();
        };
        menu.Closed += (_, _) => _tree.ClearContextNode();
        return menu;
    }
}
