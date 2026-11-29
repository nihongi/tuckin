namespace TuckIn;

/// <summary>
/// Organizes the よく使うフォルダ list: reorder, rename, change the location, add and remove.
/// Works on a copy; <see cref="Result"/> holds the edited list after OK.
/// A name is optional (the menu then shows the full path); an empty name box shows the folder's own
/// name in gray, and Tab there types it in.
/// </summary>
internal sealed class FavoritesDialog : Form
{
    private readonly List<FavoriteFolder> _items;
    private readonly string? _currentFolder;
    private readonly ListView _list;
    private readonly TextBox _name;
    private readonly TextBox _path;
    private readonly Button _browse;
    private readonly Button _up;
    private readonly Button _down;
    private readonly Button _remove;
    private bool _updatingFields;

    public FavoritesDialog(IEnumerable<FavoriteFolder> favorites, string? currentFolder)
    {
        _items = favorites.Select(f => f.Clone()).ToList();
        _currentFolder = currentFolder;

        Text = T("よく使うフォルダの整理", "Organize Favorites");
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        ShowIcon = false;
        StartPosition = FormStartPosition.CenterParent;
        // Sizes below are written for 96 DPI and scaled when the dialog loads.
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(640, 400);
        MinimumSize = new Size(480, 320);

        _list = new ListView
        {
            View = View.Details,
            FullRowSelect = true,
            HideSelection = false,
            MultiSelect = false,
            Dock = DockStyle.Fill,
        };
        _list.Columns.Add(T("名前", "Name"), 180);
        _list.Columns.Add(T("場所", "Location"), 400);
        _list.SelectedIndexChanged += (_, _) => ShowSelected();

        var add = new Button { Text = T("追加(&A)...", "&Add..."), AutoSize = true, Dock = DockStyle.Top };
        _up = new Button { Text = T("上へ(&U)", "Move &Up"), AutoSize = true, Dock = DockStyle.Top };
        _down = new Button { Text = T("下へ(&D)", "Move &Down"), AutoSize = true, Dock = DockStyle.Top };
        _remove = new Button { Text = T("削除(&R)", "&Remove"), AutoSize = true, Dock = DockStyle.Top };
        add.Click += (_, _) => AddFolder();
        _up.Click += (_, _) => MoveSelected(-1);
        _down.Click += (_, _) => MoveSelected(+1);
        _remove.Click += (_, _) => RemoveSelected();
        var side = new Panel { Dock = DockStyle.Right, Width = 110, Padding = new Padding(8, 0, 0, 0) };
        // Docked to the top in reverse order of appearance.
        foreach (var b in new[] { _remove, new Button { Visible = false, Height = 8, Dock = DockStyle.Top }, _down, _up, add }) side.Controls.Add(b);

        _name = new TextBox { Dock = DockStyle.Fill };
        _path = new TextBox { Dock = DockStyle.Fill };
        _browse = new Button { Text = T("参照(&B)...", "&Browse..."), AutoSize = true };
        _name.TextChanged += (_, _) => UpdateSelected();
        _path.TextChanged += (_, _) => UpdateSelected();
        _browse.Click += (_, _) => BrowseForSelected();

        var fields = new TableLayoutPanel { Dock = DockStyle.Bottom, ColumnCount = 3, RowCount = 3, AutoSize = true, Padding = new Padding(0, 8, 0, 0) };
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fields.Controls.Add(new Label { Text = T("名前(&N):", "&Name:"), AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        fields.Controls.Add(_name, 1, 0);
        fields.SetColumnSpan(_name, 2);
        fields.Controls.Add(new Label { Text = T("場所(&L):", "&Location:"), AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
        fields.Controls.Add(_path, 1, 1);
        fields.Controls.Add(_browse, 2, 1);
        var hint = new Label
        {
            Text = T("名前が空のときは、メニューにフルパスを出します。" + Environment.NewLine + "空の名前の欄で Tab キーを押すと、灰色のフォルダ名が入ります。",
                     "With no name, the menu shows the full path." + Environment.NewLine + "Press Tab in an empty Name box to fill in the folder name shown in gray."),
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(3, 4, 3, 0),
        };
        fields.Controls.Add(hint, 1, 2);
        fields.SetColumnSpan(hint, 2);

        var ok = new Button { Text = "OK", AutoSize = true, MinimumSize = new Size(88, 0) };
        var cancel = new Button { Text = T("キャンセル", "Cancel"), AutoSize = true, MinimumSize = new Size(88, 0), DialogResult = DialogResult.Cancel };
        ok.Click += (_, _) => Accept();
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(0, 8, 0, 0) };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);

        var body = new Panel { Dock = DockStyle.Fill };
        body.Controls.Add(_list);
        body.Controls.Add(side);

        var root = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12) };
        root.Controls.Add(body);
        root.Controls.Add(fields);
        root.Controls.Add(buttons);
        Controls.Add(root);

        AcceptButton = ok;
        CancelButton = cancel;
        RefreshList(_items.Count > 0 ? 0 : -1);
    }

    public List<FavoriteFolder> Result => _items;

    private int SelectedIndex => _list.SelectedIndices.Count > 0 ? _list.SelectedIndices[0] : -1;

    private void RefreshList(int select)
    {
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var f in _items) _list.Items.Add(new ListViewItem(new[] { f.Name, f.Path }));
        _list.EndUpdate();
        if (select >= 0 && select < _items.Count)
        {
            _list.Items[select].Selected = true;
            _list.Items[select].Focused = true;
            _list.EnsureVisible(select);
        }
        ShowSelected();
    }

    private void ShowSelected()
    {
        int i = SelectedIndex;
        _updatingFields = true;
        _name.Text = i >= 0 ? _items[i].Name : "";
        _path.Text = i >= 0 ? _items[i].Path : "";
        _updatingFields = false;
        UpdateNameSuggestion();
        _name.Enabled = _path.Enabled = _browse.Enabled = _remove.Enabled = i >= 0;
        _up.Enabled = i > 0;
        _down.Enabled = i >= 0 && i < _items.Count - 1;
    }

    private void UpdateSelected()
    {
        int i = SelectedIndex;
        if (_updatingFields || i < 0) return;
        _items[i].Name = _name.Text;
        _items[i].Path = _path.Text;
        _list.Items[i].SubItems[0].Text = _name.Text;
        _list.Items[i].SubItems[1].Text = _path.Text;
        UpdateNameSuggestion();
    }

    /// <summary>The folder's own name, shown in gray while the name box is empty.</summary>
    private void UpdateNameSuggestion()
    {
        string path = _path.Text.Trim().Trim('"');
        _name.PlaceholderText = path.Length > 0 ? FavoriteFolder.DefaultName(path) : "";
    }

    /// <summary>Tab in an empty name box types in the suggested name and stays there; otherwise Tab moves on.</summary>
    protected override bool ProcessDialogKey(Keys keyData)
    {
        if (keyData == Keys.Tab && _name.Focused && _name.TextLength == 0 && _name.PlaceholderText.Length > 0)
        {
            _name.Text = _name.PlaceholderText;
            _name.SelectionStart = _name.TextLength;
            return true;
        }
        return base.ProcessDialogKey(keyData);
    }

    private void MoveSelected(int delta)
    {
        int i = SelectedIndex;
        int j = i + delta;
        if (i < 0 || j < 0 || j >= _items.Count) return;
        (_items[i], _items[j]) = (_items[j], _items[i]);
        RefreshList(j);
        _list.Focus();
    }

    private void RemoveSelected()
    {
        int i = SelectedIndex;
        if (i < 0) return;
        _items.RemoveAt(i);
        RefreshList(Math.Min(i, _items.Count - 1));
        _list.Focus();
    }

    private void AddFolder()
    {
        using var dlg = new FolderBrowserDialog
        {
            InitialDirectory = _currentFolder ?? "",
            UseDescriptionForTitle = true,
            Description = T("よく使うフォルダに追加するフォルダ", "Folder to add to Favorites"),
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        int existing = _items.FindIndex(f => PathUtil.SamePath(f.Path, dlg.SelectedPath));
        if (existing >= 0)
        {
            RefreshList(existing);
            return;
        }
        _items.Add(new FavoriteFolder { Path = dlg.SelectedPath });
        RefreshList(_items.Count - 1);
    }

    private void BrowseForSelected()
    {
        int i = SelectedIndex;
        if (i < 0) return;
        using var dlg = new FolderBrowserDialog
        {
            InitialDirectory = Directory.Exists(_items[i].Path) ? _items[i].Path : "",
            UseDescriptionForTitle = true,
            Description = T("フォルダの場所", "Folder location"),
        };
        if (dlg.ShowDialog(this) == DialogResult.OK) _path.Text = dlg.SelectedPath;
    }

    private void Accept()
    {
        for (int i = 0; i < _items.Count; i++)
        {
            _items[i].Path = _items[i].Path.Trim().Trim('"');
            if (_items[i].Path.Length == 0)
            {
                RefreshList(i);
                MessageBox.Show(this, T("場所が空のフォルダがあります。場所を入力するか、削除してください。", "A favorite has no location. Enter one or remove it."), Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                _path.Focus();
                return;
            }
            _items[i].Name = _items[i].Name.Trim();
        }
        DialogResult = DialogResult.OK;
    }
}
