namespace TuckIn;

/// <summary>
/// Organizes the saved 配置 (ウィンドウ → 配置 → 配置の整理): reorder, rename and remove.
/// Works on a copy; <see cref="Result"/> holds the edited list after OK.
/// </summary>
internal sealed class LayoutsDialog : Form
{
    private readonly List<WindowLayout> _items;
    private readonly ListView _list;
    private readonly TextBox _name;
    private readonly Button _up;
    private readonly Button _down;
    private readonly Button _remove;
    private bool _updatingFields;

    public LayoutsDialog(IEnumerable<WindowLayout> layouts)
    {
        _items = layouts.Select(l => l.Clone()).ToList();

        Text = T("配置の整理", "Organize Layouts");
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        ShowIcon = false;
        StartPosition = FormStartPosition.CenterParent;
        // Sizes below are written for 96 DPI and scaled when the dialog loads.
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(640, 360);
        MinimumSize = new Size(480, 300);

        _list = new ListView
        {
            View = View.Details,
            FullRowSelect = true,
            HideSelection = false,
            MultiSelect = false,
            ShowItemToolTips = true,
            Dock = DockStyle.Fill,
        };
        _list.Columns.Add(T("名前", "Name"), 150);
        _list.Columns.Add(T("ウィンドウ", "Windows"), 70, HorizontalAlignment.Right);
        _list.Columns.Add(T("フォルダ", "Folders"), 260);
        _list.SelectedIndexChanged += (_, _) => ShowSelected();

        _up = new Button { Text = T("上へ(&U)", "Move &Up"), AutoSize = true, Dock = DockStyle.Top };
        _down = new Button { Text = T("下へ(&D)", "Move &Down"), AutoSize = true, Dock = DockStyle.Top };
        _remove = new Button { Text = T("削除(&R)", "&Remove"), AutoSize = true, Dock = DockStyle.Top };
        _up.Click += (_, _) => MoveSelected(-1);
        _down.Click += (_, _) => MoveSelected(+1);
        _remove.Click += (_, _) => RemoveSelected();
        var side = new Panel { Dock = DockStyle.Right, Width = 110, Padding = new Padding(8, 0, 0, 0) };
        // Docked to the top in reverse order of appearance.
        foreach (var b in new[] { _remove, new Button { Visible = false, Height = 8, Dock = DockStyle.Top }, _down, _up }) side.Controls.Add(b);

        _name = new TextBox { Dock = DockStyle.Fill };
        _name.TextChanged += (_, _) => UpdateSelected();
        var fields = new TableLayoutPanel { Dock = DockStyle.Bottom, ColumnCount = 2, RowCount = 1, AutoSize = true, Padding = new Padding(0, 8, 0, 0) };
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        fields.Controls.Add(new Label { Text = T("名前(&N):", "&Name:"), AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        fields.Controls.Add(_name, 1, 0);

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

    public List<WindowLayout> Result => _items;

    private int SelectedIndex => _list.SelectedIndices.Count > 0 ? _list.SelectedIndices[0] : -1;

    private void RefreshList(int select)
    {
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var layout in _items)
        {
            string folders = string.Join(T("、", ", "), layout.Windows.Select(w => FavoriteFolder.DefaultName(w.Path)));
            _list.Items.Add(new ListViewItem(new[] { layout.Name, layout.Windows.Count.ToString(), folders })
            {
                ToolTipText = string.Join(Environment.NewLine, layout.Windows.Select(w => w.Path)),
            });
        }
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
        _updatingFields = false;
        _name.Enabled = _remove.Enabled = i >= 0;
        _up.Enabled = i > 0;
        _down.Enabled = i >= 0 && i < _items.Count - 1;
    }

    private void UpdateSelected()
    {
        int i = SelectedIndex;
        if (_updatingFields || i < 0) return;
        _items[i].Name = _name.Text;
        _list.Items[i].SubItems[0].Text = _name.Text;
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

    private void Accept()
    {
        for (int i = 0; i < _items.Count; i++)
        {
            string name = _items[i].Name.Trim();
            string? problem = name.Length == 0
                ? T("名前が空の配置があります。名前を入力するか、削除してください。", "A layout has no name. Enter one or remove it.")
                : _items.Take(i).Any(l => string.Equals(l.Name.Trim(), name, StringComparison.CurrentCultureIgnoreCase))
                    ? T($"「{name}」という名前の配置が2つあります。どちらかの名前を変えてください。", $"Two layouts are named \"{name}\". Rename one of them.")
                    : null;
            if (problem != null)
            {
                RefreshList(i);
                MessageBox.Show(this, problem, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                _name.Focus();
                return;
            }
            _items[i].Name = name;
        }
        DialogResult = DialogResult.OK;
    }
}
