using System.Runtime.InteropServices;

namespace TuckIn;

/// <summary>
/// Folder tree with the user's home folder and every drive as roots.
/// Children are loaded when a node is first expanded. Instead of a placeholder child node,
/// unloaded nodes get the native "has children" flag, which keeps folders with tens of
/// thousands of subfolders (such as %TEMP%) quick to open.
/// </summary>
#pragma warning disable WFO5003 // IAsyncDropTarget is marked experimental; see DropCompletion
internal sealed class FolderTreeView : TreeView, IAsyncDropTarget
#pragma warning restore WFO5003
{
    private static readonly Color ReadOnlyColor = Color.FromArgb(0, 128, 0);

    /// <summary>What each node's Tag holds.</summary>
    private sealed class FolderTag(string path)
    {
        public string Path { get; } = path;
        public bool Loaded { get; set; }

        /// <summary>A network computer (\\NAME), whose children are its shares, read off the UI thread.</summary>
        public bool IsServer { get; } = Network.IsServerPath(path);

        public bool Loading { get; set; }

        /// <summary>Not loaded, but known to have no subfolders (it was shown in the list), so it has no "+".</summary>
        public bool KnownEmpty { get; set; }
    }

    /// <summary>Raised when a computer's shares could not be read (it is off, or the sign-in failed).</summary>
    public event EventHandler<(string Server, string Message)>? ServerError;

    private readonly ImageList _images;
    private bool _suppressSelectEvent;

    /// <summary>Raised when the user selects a folder (not when <see cref="SelectPath"/> does).</summary>
    public event EventHandler<string>? FolderSelected;

    public FolderTreeView()
    {
        _activation = new LateActivation(this);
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

    /// <summary>The home folder, the drives, then the network computers the user has added.</summary>
    public void LoadRoots(IReadOnlyList<string> computers)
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
            roots.AddRange(ReadDrives().Select(d => CreateNode(d.Path, d.Text, FileAttributes.Directory)));
            // Nothing is asked of the network here: a computer's shares are read when it is opened.
            roots.AddRange(computers.Select(CreateServerNode));
            Nodes.AddRange(roots.ToArray());
            foreach (var node in roots) SetHasChildren(node, true);
        }
        finally
        {
            EndUpdate();
        }
    }

    /// <summary>A drive as the tree shows it: its root (E:\) and its name ("USB DRIVE (E:)").</summary>
    public sealed record DriveRoot(string Path, string Text);

    /// <summary>The drives Windows has now, with their volume names.</summary>
    public static List<DriveRoot> ReadDrives()
    {
        var drives = new List<DriveRoot>();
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
            drives.Add(new DriveRoot(drive.Name, text));
        }
        return drives;
    }

    private static bool IsDriveNode(TreeNode node) =>
        node.Tag is FolderTag { IsServer: false } tag && tag.Path.Length == 3 && DriveChanges.LetterOf(tag.Path) != null;

    /// <summary>
    /// Makes the tree's drives <paramref name="drives"/> (a USB drive was plugged in or removed), leaving the
    /// other roots and the drives that stayed as they are. The drives in <paramref name="changed"/> that are
    /// still there (a card reader whose card came or went) are closed and read again when next opened.
    /// </summary>
    public void UpdateDrives(IReadOnlyList<DriveRoot> drives, IReadOnlyCollection<char> changed)
    {
        bool Changed(TreeNode node) => PathOf(node) is { } p && DriveChanges.LetterOf(p) is { } l && changed.Contains(l);

        var current = Nodes.Cast<TreeNode>().Where(IsDriveNode).ToList();
        var gone = current.Where(n => !drives.Any(d => PathUtil.SamePath(d.Path, PathOf(n)))).ToList();
        if (_editorNode != null && (gone.Concat(current.Where(Changed)).Any(n => IsSameOrUnder(_editorNode, n))))
            _editor?.End(commit: false);

        // Removing or closing the node of the shown folder would make the TreeView select (and navigate to) another one.
        _suppressSelectEvent = true;
        BeginUpdate();
        try
        {
            foreach (var node in gone) Nodes.Remove(node);
            // The drives come after the home folder, in Windows' order (by letter).
            int index = Nodes.Count > 0 && !IsDriveNode(Nodes[0]) && Nodes[0].Tag is FolderTag { IsServer: false } ? 1 : 0;
            foreach (var drive in drives)
            {
                var node = current.FirstOrDefault(n => PathUtil.SamePath(PathOf(n), drive.Path));
                if (node == null || gone.Contains(node))
                {
                    node = CreateNode(drive.Path, drive.Text, FileAttributes.Directory);
                    Nodes.Insert(index, node);
                    SetHasChildren(node, true);
                }
                else
                {
                    if (node.Text != drive.Text) node.Text = drive.Text;
                    if (Changed(node)) ResetDrive(node);
                }
                index++;
            }
        }
        finally
        {
            EndUpdate();
            _suppressSelectEvent = false;
        }
    }

    /// <summary>Closes a drive and forgets its folders, so they are read again; its icon is read again too.</summary>
    private void ResetDrive(TreeNode node)
    {
        if (node.Tag is not FolderTag tag) return;
        node.Collapse();
        node.Nodes.Clear();
        tag.Loaded = false;
        tag.KnownEmpty = false;
        node.ImageKey = ImageKeyFor(tag.Path, open: false);
        node.SelectedImageKey = ImageKeyFor(tag.Path, open: true);
        SetHasChildren(node, true);
    }

    private static bool IsSameOrUnder(TreeNode node, TreeNode ancestor)
    {
        for (var n = node; n != null; n = n.Parent)
        {
            if (n == ancestor) return true;
        }
        return false;
    }

    private TreeNode CreateServerNode(string server) => CreateNode(server, PathUtil.LastName(server), FileAttributes.Directory);

    /// <summary>Adds and removes network computers at the end of the tree, leaving the other roots as they are.</summary>
    public void SetComputers(IReadOnlyList<string> computers)
    {
        var current = Nodes.Cast<TreeNode>().Where(n => n.Tag is FolderTag { IsServer: true }).ToList();
        foreach (var node in current)
        {
            if (!computers.Any(c => string.Equals(c, PathOf(node), StringComparison.OrdinalIgnoreCase))) Nodes.Remove(node);
        }
        foreach (var server in computers)
        {
            if (current.Any(n => string.Equals(PathOf(n), server, StringComparison.OrdinalIgnoreCase))) continue;
            var node = CreateServerNode(server);
            Nodes.Add(node);
            SetHasChildren(node, true);
        }
    }

    // ---- network computers ------------------------------------------------------------------------

    /// <summary>
    /// Reads the shares of a computer node off the UI thread and shows them under it. With
    /// <paramref name="signIn"/>, Windows may ask for a user name and password when access is refused.
    /// </summary>
    private async void LoadServer(TreeNode node, bool signIn)
    {
        if (node.Tag is not FolderTag { IsServer: true } tag || tag.Loading) return;
        tag.Loading = true;
        if (!tag.Loaded && node.Nodes.Count == 0)
            node.Nodes.Add(new TreeNode(T("読み込み中…", "Loading…")) { ForeColor = SystemColors.GrayText });

        var shares = await Task.Run(() => Network.ListShares(tag.Path));
        if (!shares.Ok && signIn && Network.NeedsSignIn(shares.Error) && node.TreeView == this)
        {
            if (Network.Connect(FindForm() ?? (IWin32Window)this, tag.Path + @"\IPC$", out _))
                shares = await Task.Run(() => Network.ListShares(tag.Path));
        }
        tag.Loading = false;
        if (node.TreeView != this) return; // removed meanwhile

        if (shares.Ok)
        {
            ApplyShares(node, shares.Names);
            return;
        }
        // Leave it closed with its "+", so opening it again tries again.
        foreach (var placeholder in node.Nodes.Cast<TreeNode>().Where(n => n.Tag == null).ToList()) node.Nodes.Remove(placeholder);
        if (!tag.Loaded) node.Collapse();
        SetHasChildren(node, true);
        ServerError?.Invoke(this, (tag.Path, Network.Message(shares.Error)));
    }

    /// <summary>Shows <paramref name="shares"/> under the computer <paramref name="server"/> (read by the list, for example).</summary>
    public void ApplyShares(string server, IReadOnlyList<string> shares)
    {
        var node = Nodes.Cast<TreeNode>().FirstOrDefault(n => string.Equals(PathOf(n), server, StringComparison.OrdinalIgnoreCase));
        if (node != null) ApplyShares(node, shares);
    }

    private void ApplyShares(TreeNode node, IReadOnlyList<string> shares)
    {
        if (node.Tag is not FolderTag tag) return;
        var names = new HashSet<string>(shares, StringComparer.OrdinalIgnoreCase);
        _suppressSelectEvent = true;
        BeginUpdate();
        try
        {
            // Shares that went away are removed, unless the selection is in one (a hidden share the user typed).
            foreach (var child in node.Nodes.Cast<TreeNode>().ToList())
            {
                bool keep = child.Tag != null && (names.Contains(NameOf(child)) || IsOnSelectedPath(child));
                if (!keep) node.Nodes.Remove(child);
            }
            foreach (var share in shares)
            {
                if (node.Nodes.Cast<TreeNode>().Any(n => string.Equals(NameOf(n), share, StringComparison.OrdinalIgnoreCase))) continue;
                InsertSorted(node, CreateNode(tag.Path + @"\" + share, share, FileAttributes.Directory));
            }
            tag.Loaded = true;
            SetHasChildren(node, node.Nodes.Count > 0);
        }
        finally
        {
            EndUpdate();
            _suppressSelectEvent = false;
        }
    }

    private bool IsOnSelectedPath(TreeNode node)
    {
        for (var n = SelectedNode; n != null; n = n.Parent)
        {
            if (n == node) return true;
        }
        return false;
    }

    /// <summary>Adds a child in name order and gives it its "+".</summary>
    private void InsertSorted(TreeNode parent, TreeNode child)
    {
        int i = 0;
        while (i < parent.Nodes.Count && Native.StrCmpLogicalW(NameOf(parent.Nodes[i]), NameOf(child)) < 0) i++;
        parent.Nodes.Insert(i, child);
        SetHasChildren(child, true);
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

    private void Populate(TreeNode node, bool signIn = false)
    {
        if (node.Tag is not FolderTag tag) return;
        if (tag.IsServer)
        {
            LoadServer(node, signIn);
            return;
        }
        List<DirectoryInfo> dirs;
        try
        {
            dirs = new DirectoryInfo(PathUtil.ForIo(tag.Path))
                .EnumerateDirectories("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 })
                .Where(d => Visibility.Current.IsShown(d.Attributes))
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            dirs = new List<DirectoryInfo>();
        }
        dirs.Sort((a, b) => Native.StrCmpLogicalW(a.Name, b.Name));

        var children = dirs.Select(d => CreateNode(PathUtil.FromIo(d.FullName), d.Name, d.Attributes)).ToArray();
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

    /// <summary>Brings the children of the selected node up to date.</summary>
    public void RefreshSelected()
    {
        if (SelectedNode is { } node && IsLoaded(node)) SyncChildren(node);
    }

    /// <summary>
    /// Brings the children of <paramref name="folder"/> up to date if that node is loaded,
    /// keeping the expanded state of the folders that are still there.
    /// </summary>
    public void RefreshFolder(string folder)
    {
        if (FindLoadedNode(folder) is { } node && IsLoaded(node)) SyncChildren(node);
    }

    /// <summary>
    /// Like <see cref="RefreshFolder(string)"/>, with the folders the list has just read from
    /// <paramref name="folder"/>, so they are not read again. A node whose children are not loaded yet
    /// keeps them unloaded (a folder with thousands of subfolders is not put in the tree until it is opened),
    /// but gets its "+" only if it has subfolders, as File Explorer does once a folder has been opened.
    /// </summary>
    public void RefreshFolder(string folder, IEnumerable<FileEntry> entries)
    {
        if (FindLoadedNode(folder) is not { Tag: FolderTag { IsServer: false } tag } node) return;
        var dirs = entries.Where(e => e.IsDirectory && !e.IsParent);
        if (tag.Loaded)
        {
            ApplyChildren(node, dirs.Select(e => new ChildFolder(e.Name, e.FullPath, e.Attributes)).ToList());
            return;
        }
        tag.KnownEmpty = !dirs.Any();
        SetHasChildren(node, !tag.KnownEmpty);
    }

    /// <summary>Brings every loaded folder up to date (after the hidden items setting changed).</summary>
    public void RefreshAll()
    {
        foreach (TreeNode root in Nodes) RefreshLoaded(root);
    }

    private void RefreshLoaded(TreeNode node)
    {
        if (!IsLoaded(node)) return;
        SyncChildren(node);
        foreach (TreeNode child in node.Nodes) RefreshLoaded(child);
    }

    private static string NameOf(TreeNode node) => PathOf(node) is { } p ? PathUtil.LastName(p) : "";

    private void SyncChildren(TreeNode node)
    {
        if (node.Tag is not FolderTag tag) return;
        if (tag.IsServer)
        {
            LoadServer(node, signIn: false);
            return;
        }
        List<ChildFolder> dirs;
        try
        {
            dirs = new DirectoryInfo(PathUtil.ForIo(tag.Path))
                .EnumerateDirectories("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 })
                .Where(d => Visibility.Current.IsShown(d.Attributes))
                .Select(d => new ChildFolder(d.Name, PathUtil.FromIo(d.FullName), d.Attributes))
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return;
        }
        ApplyChildren(node, dirs);
    }

    private sealed record ChildFolder(string Name, string Path, FileAttributes Attributes);

    /// <summary>Makes the children of <paramref name="node"/> the folders <paramref name="dirs"/>.</summary>
    private void ApplyChildren(TreeNode node, List<ChildFolder> dirs)
    {
        dirs.Sort((a, b) => Native.StrCmpLogicalW(a.Name, b.Name));
        // Already up to date (the usual case, as when only files changed): the tree is left alone, so it does not redraw.
        if (node.Nodes.Count == dirs.Count && dirs.Select((d, k) => node.Nodes[k].Tag != null && node.Nodes[k].Text == d.Name).All(same => same))
        {
            SetHasChildren(node, dirs.Count > 0);
            return;
        }
        var names = new HashSet<string>(dirs.Select(d => d.Name), StringComparer.OrdinalIgnoreCase);

        // Removing the selected node would make the TreeView select (and navigate to) another one.
        _suppressSelectEvent = true;
        BeginUpdate();
        try
        {
            int i = 0;
            foreach (var d in dirs)
            {
                while (i < node.Nodes.Count && !names.Contains(NameOf(node.Nodes[i]))) node.Nodes.RemoveAt(i);
                if (i < node.Nodes.Count && string.Equals(NameOf(node.Nodes[i]), d.Name, StringComparison.OrdinalIgnoreCase))
                {
                    if (node.Nodes[i].Text != d.Name) node.Nodes[i].Text = d.Name; // case-only rename
                    i++;
                    continue;
                }
                var created = CreateNode(d.Path, d.Name, d.Attributes);
                node.Nodes.Insert(i, created);
                SetHasChildren(created, true);
                i++;
            }
            while (i < node.Nodes.Count) node.Nodes.RemoveAt(i);
            SetHasChildren(node, node.Nodes.Count > 0);
        }
        finally
        {
            EndUpdate();
            _suppressSelectEvent = false;
        }
    }

    /// <summary>The node for <paramref name="path"/> if it is already in the tree (nothing is loaded to find it).</summary>
    private TreeNode? FindLoadedNode(string path)
    {
        string target = Path.TrimEndingDirectorySeparator(path);
        TreeNode? best = null;
        TreeNode? bestRoot = null;
        foreach (TreeNode root in Nodes)
        {
            if (PathOf(root) is not { } rp || !PathUtil.IsSameOrUnder(target, rp)) continue;
            var node = root;
            bool found = true;
            string rootTrimmed = Path.TrimEndingDirectorySeparator(rp);
            string rest = rootTrimmed.Length < target.Length ? target[rootTrimmed.Length..] : "";
            foreach (var segment in rest.Split('\\', StringSplitOptions.RemoveEmptyEntries))
            {
                TreeNode? next = null;
                foreach (TreeNode child in node.Nodes)
                {
                    if (string.Equals(NameOf(child), segment, StringComparison.OrdinalIgnoreCase))
                    {
                        next = child;
                        break;
                    }
                }
                if (next == null)
                {
                    found = false;
                    break;
                }
                node = next;
            }
            // Prefer the deepest root that contains the path (the home folder over drive C:).
            if (found && (best == null || rootTrimmed.Length > Path.TrimEndingDirectorySeparator(PathOf(bestRoot!) ?? "").Length))
            {
                best = node;
                bestRoot = root;
            }
        }
        return best;
    }

    // ---- rename ---------------------------------------------------------------------------

    private InlineNameEditor? _editor;
    private TreeNode? _editorNode; // the node being renamed

    /// <summary>Raised when the user finishes editing a folder name with a different, valid name.</summary>
    public event EventHandler<RenameRequestedEventArgs>? RenameRequested;

    /// <summary>Starts editing a folder name in place: <paramref name="path"/>, or the context/selected node.</summary>
    public void BeginRename(string? path = null)
    {
        var node = path == null ? _contextNode ?? SelectedNode : FindLoadedNode(path);
        // The home folder, drives, computers and shares are not renamed here.
        if (node?.Parent == null || PathOf(node) is not { } folder || Network.IsShareRoot(folder)) return;
        _editor?.End(commit: false);
        node.EnsureVisible();

        var text = node.Bounds;
        int width = Math.Max(text.Width + TextRenderer.MeasureText("MMMMMMMM", Font).Width, LogicalToDeviceUnits(120));
        var bounds = new Rectangle(text.X - 2, text.Y - 1, Math.Min(width, ClientSize.Width - text.X + 2), text.Height + 2);
        var editor = new InlineNameEditor(this, bounds, Font, node.Text, selectBaseName: false,
            newName => RenameRequested?.Invoke(this, new RenameRequestedEventArgs(folder, newName)));
        editor.Closed += (_, _) =>
        {
            if (_editor != editor) return;
            _editor = null;
            _editorNode = null;
        };
        _editor = editor;
        _editorNode = node;
    }

    private const int WM_HSCROLL = 0x114;
    private const int WM_MOUSEWHEEL = 0x20A;

    private const int WM_LBUTTONDOWN = 0x201;
    private const int WM_LBUTTONUP = 0x202;
    private const int WM_LBUTTONDBLCLK = 0x203;

    private readonly LateActivation _activation;

    protected override void WndProc(ref Message m)
    {
        // The edit box does not move with the tree, so scrolling finishes the edit.
        if (_editor != null && (m.Msg == WM_VSCROLL || m.Msg == WM_HSCROLL || m.Msg == WM_MOUSEWHEEL)) _editor.End(commit: true);
        if (m.Msg == LateActivation.WM_MOUSEACTIVATE && _activation.Handle(ref m, CanDragAt)) return;
        // Clicking a folder whose name is cut off at the right would scroll the tree to the end of the name.
        if (m.Msg is WM_LBUTTONDOWN or WM_LBUTTONDBLCLK)
        {
            var message = m;
            _activation.HandlePress(() => KeepHorizontalScroll(() => base.WndProc(ref message)));
            m.Result = message.Result;
            // The tree waits in here until the button is released or a drag starts.
            if (MouseButtons != MouseButtons.Left) _activation.Released();
            return;
        }
        base.WndProc(ref m);
        if (m.Msg == WM_LBUTTONUP) _activation.Released();
    }

    private bool CanDragAt(Point pt)
    {
        var hit = HitTest(pt);
        return hit.Location is TreeViewHitTestLocations.Label or TreeViewHitTestLocations.Image && DragPath(hit.Node) != null;
    }

    // ---- horizontal scroll ---------------------------------------------------------------------

    private const int SB_HORZ = 0;
    private const int SB_THUMBPOSITION = 4;

    [DllImport("user32.dll")]
    private static extern int GetScrollPos(IntPtr hWnd, int bar);

    /// <summary>
    /// Runs <paramref name="action"/> (which may select or show a node) without letting the tree scroll
    /// sideways to show the whole name, which Windows does whenever it shows a node. Only if the start of
    /// <paramref name="show"/> (its icon and the first letters of its name) would be out of view, the tree
    /// scrolls just far enough to bring it in.
    /// </summary>
    private void KeepHorizontalScroll(Action action, TreeNode? show = null)
    {
        if (!IsHandleCreated)
        {
            action();
            return;
        }
        int before = GetScrollPos(Handle, SB_HORZ);
        action();
        int now = GetScrollPos(Handle, SB_HORZ);
        int target = before;
        if (show != null && show.TreeView == this && show.IsVisible)
        {
            int icon = ImageList?.ImageSize.Width ?? 0;
            int start = show.Bounds.Left + now - icon - LogicalToDeviceUnits(4); // where the node starts, from the left of the whole tree
            int enough = icon + LogicalToDeviceUnits(48); // the icon and a few letters
            if (start < before || start + enough > before + ClientSize.Width) target = Math.Max(0, start - Indent);
        }
        if (target != now) SendMessage(Handle, WM_HSCROLL, (IntPtr)(SB_THUMBPOSITION | (target << 16)), IntPtr.Zero);
    }

    /// <summary>Expands the tree down to <paramref name="path"/> without selecting it.</summary>
    public void ExpandTo(string path)
    {
        var current = SelectedNode;
        SelectPath(path);
        if (SelectedNode is { } node) node.Expand();
        _suppressSelectEvent = true;
        try
        {
            KeepHorizontalScroll(() => SelectedNode = current, current);
        }
        finally
        {
            _suppressSelectEvent = false;
        }
    }


    /// <summary>
    /// Collapses every folder, then opens the way down to the selected folder (the one shown in the list)
    /// again, so that it stays selected and in view. Collapsing a parent of the selection moves the
    /// selection to it, which must not take the list to that folder.
    /// </summary>
    public void CollapseAllButSelected()
    {
        _editor?.End(commit: true);
        var selected = SelectedNode;
        BeginUpdate();
        _suppressSelectEvent = true;
        try
        {
            CollapseAll();
            if (selected != null)
            {
                selected.EnsureVisible();
                SelectedNode = selected;
            }
        }
        finally
        {
            _suppressSelectEvent = false;
            EndUpdate();
        }
        // Collapsing makes the tree narrow, so it may scroll back to the left; only the end of the name is not chased.
        if (selected != null) KeepHorizontalScroll(selected.EnsureVisible, selected);
    }

    protected override void OnBeforeCollapse(TreeViewCancelEventArgs e)
    {
        _editor?.End(commit: true);
        base.OnBeforeCollapse(e);
    }

    protected override void OnBeforeExpand(TreeViewCancelEventArgs e)
    {
        _editor?.End(commit: true);
        base.OnBeforeExpand(e);
        if (e.Node != null && !IsLoaded(e.Node)) Populate(e.Node, signIn: true);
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
            if (!IsLoaded(node)) SetHasChildren(node, node.Tag is not FolderTag { KnownEmpty: true });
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

    /// <summary>Where a context menu should appear: at the mouse after a right-click, else below the selected folder.</summary>
    public Point ContextMenuPoint
    {
        get
        {
            if (_contextNode != null || SelectedNode is not { } node) return MousePosition;
            var b = node.Bounds;
            return PointToScreen(new Point(b.Left, b.Bottom));
        }
    }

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
            bool server = node.Tag is FolderTag { IsServer: true };
            // A computer's shares come later from the network; the one needed now is added on its own.
            if (!IsLoaded(node) && !server) Populate(node);
            TreeNode? next = FindChild(node, segment);
            if (next == null && !server && IsLoaded(node))
            {
                // Read earlier, before another app made this folder: read it again.
                SyncChildren(node);
                next = FindChild(node, segment);
            }
            if (next == null && server && PathOf(node) is { } serverPath)
            {
                foreach (var placeholder in node.Nodes.Cast<TreeNode>().Where(n => n.Tag == null).ToList()) node.Nodes.Remove(placeholder);
                next = CreateNode(serverPath + @"\" + segment, segment, FileAttributes.Directory);
                InsertSorted(node, next);
            }
            if (next == null) break;
            node = next;
        }

        _suppressSelectEvent = true;
        try
        {
            KeepHorizontalScroll(() =>
            {
                SelectedNode = node;
                node.EnsureVisible();
            }, node);
        }
        finally
        {
            _suppressSelectEvent = false;
        }
    }

    private static TreeNode? FindChild(TreeNode node, string name)
    {
        foreach (TreeNode child in node.Nodes)
        {
            if (PathOf(child) is { } path && string.Equals(PathUtil.LastName(path), name, StringComparison.OrdinalIgnoreCase)) return child;
        }
        return null;
    }

    // ---- drag source -----------------------------------------------------------------------

    /// <summary>
    /// Dragging a folder out of the tree, as from the list: dropped in TuckIn or File Explorer it is
    /// moved on the same drive and copied to another one. Drives, the home folder and computers are
    /// not dragged; a whole share can only be copied (see <see cref="DropRules"/>).
    /// </summary>
    protected override void OnItemDrag(ItemDragEventArgs e)
    {
        base.OnItemDrag(e);
        if (e.Button != MouseButtons.Left || DragPath(e.Item as TreeNode) is not { } path) return;
        _editor?.End(commit: true);
        DropCompletion.DoOwnDrag(this, new DataObject(DataFormats.FileDrop, new[] { path }),
            DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link, fromBehind: _activation.DragStarts());
    }

    /// <summary>The folder to drag for a node, or null for one that is not dragged.</summary>
    private static string? DragPath(TreeNode? node)
    {
        if (node == null || PathOf(node) is not { } path) return null;
        if (Network.IsServerPath(path) || PathUtil.SamePath(path, HomePath)) return null;
        if (!Network.IsUnc(path) && Path.GetPathRoot(path) is { } root && PathUtil.SamePath(root, path)) return null;
        return path;
    }

    // ---- drop target ----------------------------------------------------------------------

    private const int TVM_SELECTITEM = 0x110B;
    private const int TVGN_DROPHILITE = 0x8;
    private const int WM_VSCROLL = 0x115;
    private const int SB_LINEUP = 0;
    private const int SB_LINEDOWN = 1;

    private DropData? _dragData;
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
        _dragData = DropData.From(e.Data);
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
        DropCompletion.WaitInDrop(Drop(e));
    }

#pragma warning disable WFO5003 // IAsyncDropTarget is marked experimental; see DropCompletion
    // Drops from sources that support asynchronous drops (File Explorer) come here, on a thread-pool thread, instead of OnDragDrop.
    void IAsyncDropTarget.OnAsyncDragDrop(DragEventArgs e) => DropCompletion.RunAsyncDrop(this, e, Drop);
#pragma warning restore WFO5003

    /// <summary>Starts the copy or move for a drop (on the UI thread) and returns it, if there is one.</summary>
    private Task? Drop(DragEventArgs e)
    {
        // Read what is dropped again: a source may name the real items only now that the mouse button is up
        // (7-Zip takes them out of the archive then; while dragging, it names only its temporary folder).
        _dragData = DropData.From(e.Data) ?? _dragData;
        UpdateDrop(e);
        var effect = e.Effect;
        var data = _dragData;
        string? target = PathOf(_dropNode);
        EndDrag();
        // TuckIn carries out the operation itself, so the drag source must not delete anything.
        e.Effect = DragDropEffects.None;
        if (data == null || target == null || effect == DragDropEffects.None) return null;
        var args = new FilesDroppedEventArgs(data, target, DropRules.ToKind(effect));
        FilesDropped?.Invoke(this, args);
        return args.Operation;
    }

    private void EndDrag()
    {
        SetDropNode(null);
        _dragData = null;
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

        if (_dragData == null || PathOf(node) is not { } target)
        {
            e.Effect = DragDropEffects.None;
            SetDropNode(null);
            return;
        }
        e.Effect = DropRules.Choose(e, _dragData, target);
        SetDropNode(e.Effect == DragDropEffects.None ? null : node);
    }
}
