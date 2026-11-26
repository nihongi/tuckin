using System.Runtime.InteropServices;

namespace TuckIn;

/// <summary>
/// Folder tree with the user's home folder and every drive as roots.
/// Children are loaded when a node is first expanded. Instead of a placeholder child node,
/// unloaded nodes get the native "has children" flag, which keeps folders with tens of
/// thousands of subfolders (such as %TEMP%) quick to open.
/// </summary>
internal sealed class FolderTreeView : TreeView
{
    private static readonly Color ReadOnlyColor = Color.FromArgb(0, 128, 0);

    /// <summary>What each node's Tag holds.</summary>
    private sealed class FolderTag(string path)
    {
        public string Path { get; } = path;
        public bool Loaded { get; set; }
    }

    private readonly ImageList _images;
    private bool _suppressSelectEvent;

    /// <summary>Raised when the user selects a folder (not when <see cref="SelectPath"/> does).</summary>
    public event EventHandler<string>? FolderSelected;

    public FolderTreeView()
    {
        HideSelection = false;
        ShowLines = true;
        ShowRootLines = true;
        ShowPlusMinus = true;
        AllowDrop = true;
        _images = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = SystemInformation.SmallIconSize };
        ImageList = _images;
    }

    public static string HomePath => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private static string? PathOf(TreeNode? node) => (node?.Tag as FolderTag)?.Path;

    private static bool IsLoaded(TreeNode node) => node.Tag is FolderTag { Loaded: true };

    /// <summary>The folder of the selected node, if any.</summary>
    public string? SelectedPath => PathOf(SelectedNode);

    public void LoadRoots()
    {
        BeginUpdate();
        try
        {
            Nodes.Clear();
            var roots = new List<TreeNode>();
            string home = HomePath;
            if (home.Length > 0)
            {
                FileAttributes attrs;
                try { attrs = File.GetAttributes(home); } catch { attrs = FileAttributes.Directory; }
                roots.Add(CreateNode(home, Path.GetFileName(home), attrs));
            }
            foreach (var drive in DriveInfo.GetDrives())
            {
                string letter = drive.Name.TrimEnd('\\');
                string text = letter;
                try
                {
                    if (drive.IsReady && drive.VolumeLabel.Length > 0) text = $"{drive.VolumeLabel} ({letter})";
                }
                catch
                {
                    // Drive not ready or access denied: keep the plain letter.
                }
                roots.Add(CreateNode(drive.Name, text, FileAttributes.Directory));
            }
            Nodes.AddRange(roots.ToArray());
            foreach (var node in roots) SetHasChildren(node, true);
        }
        finally
        {
            EndUpdate();
        }
    }

    private TreeNode CreateNode(string path, string text, FileAttributes attributes)
    {
        var node = new TreeNode(text)
        {
            Tag = new FolderTag(path),
            ImageKey = ImageKeyFor(path, open: false),
            SelectedImageKey = ImageKeyFor(path, open: true),
        };
        if ((attributes & FileAttributes.Hidden) != 0) node.ForeColor = SystemColors.GrayText;
        else if ((attributes & FileAttributes.ReadOnly) != 0) node.ForeColor = ReadOnlyColor;
        return node;
    }

    private string ImageKeyFor(string path, bool open)
    {
        string key = IconCache.Shared.KeyFor(path, isDirectory: true, open);
        if (!_images.Images.ContainsKey(key) && IconCache.Shared.Get(path, true, open) is { } icon)
            _images.Images.Add(key, icon);
        return key;
    }

    private void Populate(TreeNode node)
    {
        if (node.Tag is not FolderTag tag) return;
        List<DirectoryInfo> dirs;
        try
        {
            dirs = new DirectoryInfo(tag.Path)
                .EnumerateDirectories("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 })
                .Where(d => !FileEntry.IsProtected(d.Attributes))
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            dirs = new List<DirectoryInfo>();
        }
        dirs.Sort((a, b) => Native.StrCmpLogicalW(a.Name, b.Name));

        var children = dirs.Select(d => CreateNode(d.FullName, d.Name, d.Attributes)).ToArray();
        BeginUpdate();
        try
        {
            node.Nodes.Clear();
            node.Nodes.AddRange(children);
            foreach (var child in children) SetHasChildren(child, true);
            tag.Loaded = true;
            SetHasChildren(node, children.Length > 0);
        }
        finally
        {
            EndUpdate();
        }
    }

    /// <summary>Reloads the children of the selected node, keeping it selected.</summary>
    public void RefreshSelected()
    {
        var node = SelectedNode;
        if (node == null || !IsLoaded(node)) return;
        bool expanded = node.IsExpanded;
        Populate(node);
        if (expanded) node.Expand();
    }

    protected override void OnBeforeExpand(TreeViewCancelEventArgs e)
    {
        base.OnBeforeExpand(e);
        if (e.Node != null && !IsLoaded(e.Node)) Populate(e.Node);
    }

    protected override void OnAfterSelect(TreeViewEventArgs e)
    {
        base.OnAfterSelect(e);
        if (!_suppressSelectEvent && PathOf(e.Node) is { } path) FolderSelected?.Invoke(this, path);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // A recreated handle loses the "has children" flags; put them back.
        RestoreChildFlags(Nodes);
    }

    private void RestoreChildFlags(TreeNodeCollection nodes)
    {
        foreach (TreeNode node in nodes)
        {
            if (!IsLoaded(node)) SetHasChildren(node, true);
            else if (node.Nodes.Count > 0) RestoreChildFlags(node.Nodes);
        }
    }

    // ---- native "has children" flag ----------------------------------------------------------

    private const int TVM_SETITEMW = 0x113F;
    private const uint TVIF_HANDLE = 0x10;
    private const uint TVIF_CHILDREN = 0x40;

    [StructLayout(LayoutKind.Sequential)]
    private struct TVITEMW
    {
        public uint mask;
        public IntPtr hItem;
        public uint state;
        public uint stateMask;
        public IntPtr pszText;
        public int cchTextMax;
        public int iImage;
        public int iSelectedImage;
        public int cChildren;
        public IntPtr lParam;
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref TVITEMW lParam);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    /// <summary>Shows or hides the "+" of a node regardless of whether its children are loaded yet.</summary>
    private void SetHasChildren(TreeNode node, bool hasChildren)
    {
        if (!IsHandleCreated || node.Handle == IntPtr.Zero) return;
        var item = new TVITEMW { mask = TVIF_HANDLE | TVIF_CHILDREN, hItem = node.Handle, cChildren = hasChildren ? 1 : 0 };
        SendMessage(Handle, TVM_SETITEMW, IntPtr.Zero, ref item);
    }

    // ---- context menu target -----------------------------------------------------------------

    /// <summary>
    /// The folder a context menu should act on: the right-clicked node if any, else the selection.
    /// Right-clicking does not navigate, like Explorer.
    /// </summary>
    public string? ContextPath => PathOf(_contextNode) ?? SelectedPath;

    private TreeNode? _contextNode;

    public void ClearContextNode() => _contextNode = null;

    protected override void OnNodeMouseClick(TreeNodeMouseClickEventArgs e)
    {
        base.OnNodeMouseClick(e);
        if (e.Button == MouseButtons.Right) _contextNode = e.Node;
    }

    // ---- selecting a path ----------------------------------------------------------------------

    /// <summary>Expands the tree down to <paramref name="path"/> and selects it, without raising FolderSelected.</summary>
    public void SelectPath(string path)
    {
        string target = Path.TrimEndingDirectorySeparator(path);
        TreeNode? root = null;
        string? rootPath = null;
        foreach (TreeNode n in Nodes)
        {
            if (PathOf(n) is not { } p) continue;
            string rp = Path.TrimEndingDirectorySeparator(p);
            if (PathUtil.IsSameOrUnder(target, rp) && (rootPath == null || rp.Length > rootPath.Length))
            {
                root = n;
                rootPath = rp;
            }
        }
        if (root == null || rootPath == null) return;

        var node = root;
        string rest = target.Length > rootPath.Length ? target[rootPath.Length..] : "";
        foreach (var segment in rest.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!IsLoaded(node)) Populate(node);
            TreeNode? next = null;
            foreach (TreeNode child in node.Nodes)
            {
                if (PathOf(child) is { } cp && string.Equals(Path.GetFileName(cp), segment, StringComparison.OrdinalIgnoreCase))
                {
                    next = child;
                    break;
                }
            }
            if (next == null) break;
            node = next;
        }

        _suppressSelectEvent = true;
        try
        {
            SelectedNode = node;
            node.EnsureVisible();
        }
        finally
        {
            _suppressSelectEvent = false;
        }
    }

    // ---- drop target ----------------------------------------------------------------------

    private const int TVM_SELECTITEM = 0x110B;
    private const int TVGN_DROPHILITE = 0x8;
    private const int WM_VSCROLL = 0x115;
    private const int SB_LINEUP = 0;
    private const int SB_LINEDOWN = 1;

    private string[]? _dragPaths;
    private TreeNode? _dropNode;
    private TreeNode? _hoverNode;
    private long _hoverSince;
    private long _lastAutoScroll;

    /// <summary>Raised when files are dropped on a folder node.</summary>
    public event EventHandler<FilesDroppedEventArgs>? FilesDropped;

    private void SetDropNode(TreeNode? node)
    {
        if (node == _dropNode) return;
        _dropNode = node;
        SendMessage(Handle, TVM_SELECTITEM, new IntPtr(TVGN_DROPHILITE), node?.Handle ?? IntPtr.Zero);
    }

    protected override void OnDragEnter(DragEventArgs e)
    {
        base.OnDragEnter(e);
        _dragPaths = DropRules.GetPaths(e.Data);
        UpdateDrop(e);
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        UpdateDrop(e);
    }

    protected override void OnDragLeave(EventArgs e)
    {
        base.OnDragLeave(e);
        EndDrag();
    }

    protected override void OnDragDrop(DragEventArgs e)
    {
        base.OnDragDrop(e);
        UpdateDrop(e);
        var effect = e.Effect;
        var paths = _dragPaths;
        string? target = PathOf(_dropNode);
        EndDrag();
        // TuckIn carries out the operation itself, so the drag source must not delete anything.
        e.Effect = DragDropEffects.None;
        if (paths != null && target != null && effect != DragDropEffects.None)
            FilesDropped?.Invoke(this, new FilesDroppedEventArgs(paths, target, DropRules.ToKind(effect)));
    }

    private void EndDrag()
    {
        SetDropNode(null);
        _dragPaths = null;
        _hoverNode = null;
    }

    private void UpdateDrop(DragEventArgs e)
    {
        var pt = PointToClient(new Point(e.X, e.Y));
        long now = Environment.TickCount64;

        // Scroll when hovering near the top or bottom edge.
        int edge = ItemHeight;
        if (now - _lastAutoScroll > 120 && (pt.Y < edge || pt.Y > ClientSize.Height - edge))
        {
            SendMessage(Handle, WM_VSCROLL, new IntPtr(pt.Y < edge ? SB_LINEUP : SB_LINEDOWN), IntPtr.Zero);
            _lastAutoScroll = now;
        }

        var node = GetNodeAt(pt);
        if (node != _hoverNode)
        {
            _hoverNode = node;
            _hoverSince = now;
        }
        else if (node != null && !node.IsExpanded && now - _hoverSince > 800)
        {
            node.Expand(); // open a folder by hovering over it, like Explorer
        }

        if (_dragPaths == null || PathOf(node) is not { } target)
        {
            e.Effect = DragDropEffects.None;
            SetDropNode(null);
            return;
        }
        e.Effect = DropRules.Choose(e, _dragPaths, target);
        SetDropNode(e.Effect == DragDropEffects.None ? null : node);
    }
}
