using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Enumeration;

namespace TuckIn;

internal sealed record FoundItem(string FullPath, string Name, bool IsDirectory, long Size, DateTime LastWriteTime, FileAttributes Attributes);

/// <summary>
/// An MDI child that searches by file name in the background and lists matches as they are found.
/// </summary>
internal sealed class SearchResultForm : Form, IFileWindow
{
    private readonly MainForm _main;
    private readonly bool _includeSubfolders;
    private readonly ListView _list;
    private readonly ImageList _icons;
    private readonly Label _statusLabel;
    private readonly Button _stopButton;
    private readonly List<FoundItem> _results = new();
    private readonly ConcurrentQueue<FoundItem> _queue = new();
    private readonly System.Windows.Forms.Timer _pump;
    private readonly Stopwatch _watch = new();
    private CancellationTokenSource? _cts;
    private Task? _task;
    private volatile string _currentDir = "";
    private string _status = "";
    private ItemCounts? _counts;
    private int _folderCount; // folders among _results
    private long _fileBytes;  // total size of the files among _results

    public event EventHandler? StatusChanged;

    public SearchResultForm(MainForm main, string origin, string pattern, bool includeSubfolders)
    {
        _main = main;
        Origin = Path.TrimEndingDirectorySeparator(Path.GetFullPath(origin));
        if (Origin.EndsWith(':')) Origin += "\\";
        Pattern = pattern;
        _includeSubfolders = includeSubfolders;
        Text = T($"検索: {pattern} ― {Origin}", $"Search: {pattern} ― {Origin}");
        ShowIcon = false;

        _icons = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = SystemInformation.SmallIconSize };
        _list = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            VirtualMode = true,
            FullRowSelect = true,
            HideSelection = false,
            MultiSelect = true,
            SmallImageList = _icons,
            Font = UiFonts.List,
            BorderStyle = BorderStyle.None,
        };
        _list.Columns.Add(T("名前", "Name"), 260);
        _list.Columns.Add(T("場所", "Location"), 360);
        _list.Columns.Add(T("サイズ", "Size"), 120, HorizontalAlignment.Right);
        _list.Columns.Add(T("更新日時", "Date modified"), 140);
        _list.RetrieveVirtualItem += (_, e) => e.Item = CreateItem(_results[e.ItemIndex]);
        _list.ItemActivate += (_, _) => OpenFocused();
        _list.SelectedIndexChanged += (_, _) => UpdateStatus();
        _list.VirtualItemsSelectionRangeChanged += (_, _) => UpdateStatus();
        _list.ContextMenuStrip = BuildMenu();
        _list.ColumnClick += (_, e) =>
        {
            // Click a header to sort by it; click it again to reverse, as in Explorer.
            _sortDescending = _sortColumn == e.Column ? !_sortDescending : e.Column == 3;
            _sortColumn = e.Column;
            SortResults();
        };

        _statusLabel = new Label { AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        _stopButton = new Button { Text = T("中止", "Stop"), AutoSize = true, Dock = DockStyle.Right };
        _stopButton.Click += (_, _) => _cts?.Cancel();
        var top = new Panel { Dock = DockStyle.Top, Height = 30, Padding = new Padding(6, 3, 6, 3) };
        top.Controls.Add(_statusLabel);
        top.Controls.Add(_stopButton);

        Controls.Add(_list);
        Controls.Add(top);

        IconCache.Shared.FileIconLoaded += OnFileIconLoaded;
        _pump = new System.Windows.Forms.Timer { Interval = 200 };
        _pump.Tick += (_, _) => Pump();
    }

    public string Origin { get; }
    public string Pattern { get; }
    public string SearchOrigin => Origin;

    /// <summary>The folder of the selected item (the search origin when nothing is selected).</summary>
    public string TerminalFolder =>
        SelectedResults().FirstOrDefault() is { } r && Path.GetDirectoryName(r.FullPath) is { Length: > 0 } dir ? dir : Origin;
    public string StatusText => _status;
    public ItemCounts? Counts => _counts;

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // Scale the fixed column widths for the current DPI.
        foreach (ColumnHeader c in _list.Columns) c.Width = LogicalToDeviceUnits(c.Width);
        Start();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        IconCache.Shared.FileIconLoaded -= OnFileIconLoaded;
        _cts?.Cancel();
        _pump.Dispose();
        base.OnFormClosed(e);
    }

    // ---- searching ----------------------------------------------------------------------

    private void Start()
    {
        NameMatcher matcher;
        try
        {
            matcher = new NameMatcher(Pattern);
        }
        catch (ArgumentException ex)
        {
            SetStatus(ex.Message);
            _stopButton.Enabled = false;
            return;
        }

        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _watch.Start();
        var visibility = Visibility.Current;
        _task = Task.Run(() => Search(matcher, visibility, token), token);
        _pump.Start();
        Pump();
    }

    private void Search(NameMatcher matcher, Visibility visibility, CancellationToken token)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = _includeSubfolders,
            IgnoreInaccessible = true,
            AttributesToSkip = 0,
            ReturnSpecialDirectories = false,
        };
        var enumerable = new FileSystemEnumerable<FoundItem>(Origin,
            (ref FileSystemEntry e) => new FoundItem(e.ToFullPath(), e.FileName.ToString(), e.IsDirectory,
                e.IsDirectory ? 0 : e.Length, e.LastWriteTimeUtc.LocalDateTime, e.Attributes),
            options)
        {
            ShouldIncludePredicate = (ref FileSystemEntry e) =>
            {
                token.ThrowIfCancellationRequested();
                return visibility.IsShown(e.Attributes) && matcher.IsMatch(e.FileName);
            },
            ShouldRecursePredicate = (ref FileSystemEntry e) =>
            {
                token.ThrowIfCancellationRequested();
                // Junctions and symbolic links are not followed: they can loop back on themselves.
                if ((e.Attributes & FileAttributes.ReparsePoint) != 0 || !visibility.IsShown(e.Attributes)) return false;
                _currentDir = e.ToFullPath();
                return true;
            },
        };
        foreach (var item in enumerable) _queue.Enqueue(item);
    }

    private void Pump()
    {
        bool added = false;
        while (_queue.TryDequeue(out var item))
        {
            AddResult(item);
            added = true;
        }
        if (added) _list.VirtualListSize = _results.Count;

        if (_task == null) return;
        if (!_task.IsCompleted)
        {
            SetStatus(T($"検索中… {_results.Count:#,0} 件", $"Searching… {Found(_results.Count)}") + Fmt.Gap + RelativeDir(_currentDir));
            return;
        }

        // The task is done: drain anything left, then report how it ended.
        while (_queue.TryDequeue(out var rest)) AddResult(rest);
        _list.VirtualListSize = _results.Count;
        _pump.Stop();
        _watch.Stop();
        _stopButton.Enabled = false;
        SortResults(); // results that came in after a header was clicked take their place
        string seconds = (_watch.Elapsed.TotalSeconds).ToString("0.0");
        if (_task.IsCanceled || (_task.Exception?.InnerException is OperationCanceledException))
            SetStatus(T($"中止しました: {_results.Count:#,0} 件（{seconds} 秒）", $"Stopped: {Found(_results.Count)} ({seconds} s)"));
        else if (_task.Exception?.InnerException is { } ex)
            SetStatus(T($"検索できませんでした: {ex.Message}", $"Search failed: {ex.Message}"));
        else
            SetStatus(T($"完了: {_results.Count:#,0} 件（{seconds} 秒）", $"Done: {Found(_results.Count)} ({seconds} s)"));
        _task = null;
    }

    private void AddResult(FoundItem item)
    {
        _results.Add(item);
        if (item.IsDirectory) _folderCount++;
        else _fileBytes += item.Size;
    }

    private static string Found(int n) => n == 1 ? "1 item found" : $"{n:#,0} items found";

    private void SetStatus(string text)
    {
        _statusLabel.Text = text;
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        _status = _statusLabel.Text;
        long bytes;
        if (_list.SelectedIndices.Count > 0)
        {
            var selected = _list.SelectedIndices.Cast<int>().Where(i => i < _results.Count).Select(i => _results[i]).ToList();
            var files = selected.Where(r => !r.IsDirectory).ToList();
            _counts = new ItemCounts(selected.Count - files.Count, files.Count, Selected: true);
            bytes = files.Sum(r => r.Size);
        }
        else
        {
            _counts = new ItemCounts(_folderCount, _results.Count - _folderCount, Selected: false);
            bytes = _fileBytes;
        }
        string total = Fmt.FilesTotal(_counts.Value, bytes);
        if (total.Length > 0) _status += Fmt.Gap + total;
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    // ---- list items ------------------------------------------------------------------------

    private string RelativeDir(string fullPath)
    {
        if (fullPath.Length == 0) return "";
        string rel = Path.GetRelativePath(Origin, fullPath);
        return rel == "." ? ".\\" : ".\\" + rel;
    }

    private ListViewItem CreateItem(FoundItem r)
    {
        var item = new ListViewItem(r.Name, IconIndex(r));
        item.SubItems.Add(RelativeDir(Path.GetDirectoryName(r.FullPath) ?? ""));
        item.SubItems.Add(Fmt.Size(r.IsDirectory, r.Size));
        item.SubItems.Add(Fmt.Date(r.LastWriteTime));
        if ((r.Attributes & FileAttributes.Hidden) != 0) item.ForeColor = SystemColors.GrayText;
        return item;
    }

    private void OnFileIconLoaded(object? sender, string path)
    {
        if (PathUtil.IsSameOrUnder(path, Origin)) _list.Invalidate();
    }

    private int IconIndex(FoundItem r)
    {
        string key = IconCache.Shared.KeyFor(r.FullPath, r.IsDirectory);
        int index = _icons.Images.IndexOfKey(key);
        if (index >= 0) return index;
        if (IconCache.Shared.Get(r.FullPath, r.IsDirectory) is not { } icon) return -1;
        if (!r.IsDirectory && !IconCache.Shared.IsLoaded(key))
        {
            // The icon of its type, until the file's own has been read.
            key = IconCache.TypeKeyFor(r.FullPath);
            index = _icons.Images.IndexOfKey(key);
            if (index >= 0) return index;
        }
        _icons.Images.Add(key, icon);
        return _icons.Images.Count - 1;
    }

    private List<FoundItem> SelectedResults()
    {
        // Only what is highlighted: an item with just the focus rectangle is not acted on.
        var indices = _list.SelectedIndices.Cast<int>().OrderBy(i => i).ToList();
        return indices.Where(i => i < _results.Count).Select(i => _results[i]).ToList();
    }

    private void OpenFocused()
    {
        foreach (var r in SelectedResults().Take(16))
        {
            if (r.IsDirectory) _main.OpenExplorer(r.FullPath);
            else Shell.Open(r.FullPath, this);
        }
    }

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        var open = new ToolStripMenuItem(T("開く(&O)", "&Open"), null, (_, _) => OpenFocused());
        open.Font = new Font(open.Font, FontStyle.Bold);
        var openLocation = new ToolStripMenuItem(T("場所を開く(&L)", "Open File &Location"), null, (_, _) =>
        {
            if (SelectedResults().FirstOrDefault() is { } r && Path.GetDirectoryName(r.FullPath) is { } dir)
                _main.OpenExplorer(dir, r.Name);
        });
        var cut = new ToolStripMenuItem(T("切り取り(&T)", "Cu&t"), null, (_, _) => _main.CopyFilesToClipboard(cut: true));
        var copy = new ToolStripMenuItem(T("コピー(&C)", "&Copy"), null, (_, _) => _main.CopyFilesToClipboard(cut: false));
        var copyFull = new ToolStripMenuItem(T("フルパスをコピー(&F)", "Copy &Full Paths"), null, (_, _) => _main.CopyPaths(fullPath: true));
        var copyName = new ToolStripMenuItem(T("ファイル名をコピー(&N)", "Copy File &Names"), null, (_, _) => _main.CopyPaths(fullPath: false));
        var reveal = new ToolStripMenuItem(T("エクスプローラーで表示(&E)", "Show in &Explorer"), null, (_, _) =>
        {
            if (SelectedResults().FirstOrDefault() is { } r) Shell.RevealInExplorer(r.FullPath);
        });
        var cmd = new ToolStripMenuItem(Terminal.MenuText(TerminalKind.CommandPrompt, 'M'), null, (_, _) => Terminal.Open(TerminalKind.CommandPrompt, TerminalFolder, this));
        var powerShell = new ToolStripMenuItem(Terminal.MenuText(TerminalKind.PowerShell, 'W'), null, (_, _) => Terminal.Open(TerminalKind.PowerShell, TerminalFolder, this));
        menu.Items.AddRange(new ToolStripItem[]
        {
            open, openLocation, new ToolStripSeparator(), cut, copy, new ToolStripSeparator(), copyFull, copyName,
            new ToolStripSeparator(), reveal, cmd, powerShell,
        });
        bool ownMenu = false; // set when Windows' menu could not be made (such as for items in different folders)
        menu.Opening += (_, e) =>
        {
            var results = SelectedResults();
            if (results.Count == 0)
            {
                e.Cancel = true;
                return;
            }
            if (ownMenu)
            {
                ownMenu = false;
                return;
            }
            // Items in one folder get File Explorer's menu, with TuckIn's own commands above it.
            e.Cancel = true;
            var point = ContextMenuPoint();
            BeginInvoke(() =>
            {
                if (ShowShellMenu(results, point)) return;
                ownMenu = true;
                menu.Show(point);
            });
        };
        return menu;
    }

    /// <summary>At the mouse after a right-click; below the focused row when opened from the keyboard.</summary>
    private Point ContextMenuPoint()
    {
        var mouse = _list.PointToClient(MousePosition);
        if (_list.ClientRectangle.Contains(mouse) && _list.GetItemAt(mouse.X, mouse.Y) != null) return MousePosition;
        if (_list.FocusedItem is { } item) return _list.PointToScreen(new Point(item.Bounds.Left + 16, item.Bounds.Bottom));
        return MousePosition;
    }

    private bool ShowShellMenu(List<FoundItem> results, Point point)
    {
        var paths = results.Select(r => r.FullPath).ToList();
        var own = new List<OwnMenuItem?>
        {
            new(T("場所を開く(&L)", "Open File &Location"), () =>
            {
                if (Path.GetDirectoryName(paths[0]) is { } dir) _main.OpenExplorer(dir, results[0].Name);
            }),
            new(T("フルパスをコピー(&F)", "Copy &Full Paths"), () => _main.CopyLines(paths, fullPaths: true)),
            new(T("ファイル名をコピー(&I)", "Copy F&ile Names"), () => _main.CopyLines(results.Select(r => r.Name).ToList(), fullPaths: false)),
            new(T("エクスプローラーで表示(&X)", "Show in E&xplorer"), () => Shell.RevealInExplorer(paths[0])),
            new(Terminal.MenuText(TerminalKind.CommandPrompt, 'M'), () => Terminal.Open(TerminalKind.CommandPrompt, TerminalFolder, this)),
            new(Terminal.MenuText(TerminalKind.PowerShell, 'W'), () => Terminal.Open(TerminalKind.PowerShell, TerminalFolder, this)),
            null,
        };
        return ShellContextMenu.Show(_list, paths, point, own, verb =>
        {
            switch (verb)
            {
                case "open" or "explore" when results.All(r => r.IsDirectory):
                    foreach (var p in paths) _main.OpenExplorer(p);
                    return true;
                case "delete":
                    _main.RunDelete(paths, permanent: (ModifierKeys & Keys.Shift) != 0);
                    return true;
                case "cut" or "copy":
                    _main.SetClipboardFiles(paths, cut: verb == "cut");
                    return true;
                default:
                    return false;
            }
        }, canRename: false);
    }

    // ---- IFileWindow ------------------------------------------------------------------------

    public IReadOnlyList<string> GetTargetPaths() => SelectedResults().Select(r => r.FullPath).ToList();

    public void SelectAll()
    {
        if (_results.Count > 0) Native.ListViewSelectAll(_list);
    }

    public void SelectNone()
    {
        _list.SelectedIndices.Clear();
        UpdateStatus();
    }

    private int _sortColumn = -1;
    private bool _sortDescending;

    /// <summary>Sorts by the clicked column (name, folder, size, date); folders stay above files.</summary>
    private void SortResults()
    {
        if (_sortColumn < 0) return;
        int Key(FoundItem a, FoundItem b) => _sortColumn switch
        {
            1 => Native.StrCmpLogicalW(Path.GetDirectoryName(a.FullPath) ?? "", Path.GetDirectoryName(b.FullPath) ?? ""),
            2 => a.Size.CompareTo(b.Size),
            3 => a.LastWriteTime.CompareTo(b.LastWriteTime),
            _ => 0,
        };
        _results.Sort((a, b) =>
        {
            if (a.IsDirectory != b.IsDirectory) return a.IsDirectory ? -1 : 1;
            int c = Key(a, b);
            if (c == 0) c = Native.StrCmpLogicalW(a.Name, b.Name);
            if (c == 0) c = Native.StrCmpLogicalW(a.FullPath, b.FullPath);
            return _sortDescending ? -c : c;
        });
        string[] titles = { T("名前", "Name"), T("場所", "Location"), T("サイズ", "Size"), T("更新日時", "Date modified") };
        for (int i = 0; i < _list.Columns.Count; i++)
            _list.Columns[i].Text = titles[i] + (i == _sortColumn ? (_sortDescending ? " ▼" : " ▲") : "");
        _list.SelectedIndices.Clear();
        _list.Invalidate();
    }

    /// <summary>Drops results that no longer exist (after they were deleted or moved).</summary>
    public void RemoveMissing()
    {
        int removed = _results.RemoveAll(r => !File.Exists(r.FullPath) && !Directory.Exists(r.FullPath));
        if (removed == 0) return;
        _folderCount = _results.Count(r => r.IsDirectory);
        _fileBytes = _results.Where(r => !r.IsDirectory).Sum(r => r.Size);
        _list.SelectedIndices.Clear();
        _list.VirtualListSize = _results.Count;
        _list.Invalidate();
        UpdateStatus();
    }

    /// <summary>Search results are a snapshot; F5 does nothing here.</summary>
    public void RefreshContents()
    {
    }
}
