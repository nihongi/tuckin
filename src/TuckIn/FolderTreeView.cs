namespace TuckIn;

/// <summary>
/// Folder tree with the user's home folder and every drive as roots.
/// Children are loaded when a node is first expanded.
/// </summary>
internal sealed class FolderTreeView : TreeView
{
    private static readonly Color ReadOnlyColor = Color.FromArgb(0, 128, 0);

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
        _images = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = SystemInformation.SmallIconSize };
        ImageList = _images;
    }

    public static string HomePath => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>The folder of the selected node, if any.</summary>
    public string? SelectedPath => SelectedNode?.Tag as string;

    public void LoadRoots()
    {
        BeginUpdate();
        try
        {
            Nodes.Clear();
            string home = HomePath;
            if (home.Length > 0)
            {
                FileAttributes attrs;
                try { attrs = File.GetAttributes(home); } catch { attrs = FileAttributes.Directory; }
                Nodes.Add(CreateNode(home, Path.GetFileName(home), attrs));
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
                Nodes.Add(CreateNode(drive.Name, text, FileAttributes.Directory));
            }
        }
        finally
        {
            EndUpdate();
        }
    }

    private TreeNode CreateNode(string path, string text, FileAttributes attributes)
    {
        var node = new TreeNode(text) { Tag = path };
        string key = ImageKeyFor(path, open: false);
        string openKey = ImageKeyFor(path, open: true);
        node.ImageKey = key;
        node.SelectedImageKey = openKey;
        if ((attributes & FileAttributes.Hidden) != 0) node.ForeColor = SystemColors.GrayText;
        else if ((attributes & FileAttributes.ReadOnly) != 0) node.ForeColor = ReadOnlyColor;
        node.Nodes.Add(new TreeNode()); // placeholder so the node shows a "+" until it is expanded
        return node;
    }

    private string ImageKeyFor(string path, bool open)
    {
        string key = IconCache.Shared.KeyFor(path, isDirectory: true, open);
        if (!_images.Images.ContainsKey(key) && IconCache.Shared.Get(path, true, open) is { } icon)
            _images.Images.Add(key, icon);
        return key;
    }

    private static bool HasPlaceholder(TreeNode node) => node.Nodes.Count == 1 && node.Nodes[0].Tag == null;

    private void Populate(TreeNode node)
    {
        if (node.Tag is not string path) return;
        List<DirectoryInfo> dirs;
        try
        {
            dirs = new DirectoryInfo(path)
                .EnumerateDirectories("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 })
                .Where(d => !FileEntry.IsProtected(d.Attributes))
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            dirs = new List<DirectoryInfo>();
        }
        dirs.Sort((a, b) => Native.StrCmpLogicalW(a.Name, b.Name));

        BeginUpdate();
        try
        {
            node.Nodes.Clear();
            foreach (var d in dirs) node.Nodes.Add(CreateNode(d.FullName, d.Name, d.Attributes));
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
        if (node == null || HasPlaceholder(node)) return;
        bool expanded = node.IsExpanded;
        Populate(node);
        if (expanded) node.Expand();
    }

    protected override void OnBeforeExpand(TreeViewCancelEventArgs e)
    {
        base.OnBeforeExpand(e);
        if (e.Node != null && HasPlaceholder(e.Node)) Populate(e.Node);
    }

    protected override void OnAfterSelect(TreeViewEventArgs e)
    {
        base.OnAfterSelect(e);
        if (!_suppressSelectEvent && e.Node?.Tag is string path) FolderSelected?.Invoke(this, path);
    }

    /// <summary>
    /// The folder a context menu should act on: the right-clicked node if any, else the selection.
    /// Right-clicking does not navigate, like Explorer.
    /// </summary>
    public string? ContextPath => _contextNode?.Tag as string ?? SelectedPath;

    private TreeNode? _contextNode;

    public void ClearContextNode() => _contextNode = null;

    protected override void OnNodeMouseClick(TreeNodeMouseClickEventArgs e)
    {
        base.OnNodeMouseClick(e);
        if (e.Button == MouseButtons.Right) _contextNode = e.Node;
    }

    /// <summary>Expands the tree down to <paramref name="path"/> and selects it, without raising FolderSelected.</summary>
    public void SelectPath(string path)
    {
        string target = Path.TrimEndingDirectorySeparator(path);
        TreeNode? root = null;
        string? rootPath = null;
        foreach (TreeNode n in Nodes)
        {
            if (n.Tag is not string p) continue;
            string rp = Path.TrimEndingDirectorySeparator(p);
            if (IsSameOrUnder(target, rp) && (rootPath == null || rp.Length > rootPath.Length))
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
            if (HasPlaceholder(node)) Populate(node);
            TreeNode? next = null;
            foreach (TreeNode child in node.Nodes)
            {
                if (child.Tag is string cp && string.Equals(Path.GetFileName(cp), segment, StringComparison.OrdinalIgnoreCase))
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

    private static bool IsSameOrUnder(string path, string root)
    {
        if (string.Equals(path, root, StringComparison.OrdinalIgnoreCase)) return true;
        string prefix = root.EndsWith('\\') ? root : root + "\\";
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }
}
