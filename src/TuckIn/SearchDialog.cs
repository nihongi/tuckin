namespace TuckIn;

/// <summary>Asks where to search, for what name, and whether to include subfolders.</summary>
internal sealed class SearchDialog : Form
{
    private readonly ComboBox _origin;
    private readonly ComboBox _pattern;
    private readonly CheckBox _subfolders;

    public SearchDialog(string origin, IEnumerable<string> originHistory, IEnumerable<string> patternHistory, bool includeSubfolders)
    {
        Text = "ファイル名で検索";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ShowIcon = false;
        StartPosition = FormStartPosition.CenterParent;
        // Sizes below are written for 96 DPI and scaled when the dialog loads.
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var table = new TableLayoutPanel
        {
            ColumnCount = 3,
            RowCount = 5,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(12),
            Dock = DockStyle.Fill,
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _origin = new ComboBox { Width = 460, DropDownStyle = ComboBoxStyle.DropDown, Anchor = AnchorStyles.Left | AnchorStyles.Right };
        _origin.Items.Add(origin);
        foreach (var h in originHistory)
            if (!string.Equals(h, origin, StringComparison.OrdinalIgnoreCase)) _origin.Items.Add(h);
        _origin.Text = origin;

        var browse = new Button { Text = "参照(&B)...", AutoSize = true };
        browse.Click += (_, _) => Browse();

        _pattern = new ComboBox { Width = 460, DropDownStyle = ComboBoxStyle.DropDown, Anchor = AnchorStyles.Left | AnchorStyles.Right };
        foreach (var h in patternHistory) _pattern.Items.Add(h);
        if (_pattern.Items.Count > 0) _pattern.Text = (string)_pattern.Items[0]!;

        var hint = new Label
        {
            Text = "例: *.cs　report　*.js;*.ts\r\nワイルドカード（* ?）がないときは、名前の一部に含むものを探します。",
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(3, 0, 3, 8),
        };

        _subfolders = new CheckBox { Text = "サブフォルダも検索する(&S)", AutoSize = true, Checked = includeSubfolders };

        var ok = new Button { Text = "検索", AutoSize = true, MinimumSize = new Size(88, 0) };
        var cancel = new Button { Text = "キャンセル", AutoSize = true, MinimumSize = new Size(88, 0), DialogResult = DialogResult.Cancel };
        ok.Click += (_, _) => Accept();
        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 8, 0, 0),
        };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);

        table.Controls.Add(new Label { Text = "検索する場所(&L):", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        table.Controls.Add(_origin, 1, 0);
        table.Controls.Add(browse, 2, 0);
        table.Controls.Add(new Label { Text = "ファイル名(&N):", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
        table.Controls.Add(_pattern, 1, 1);
        table.Controls.Add(hint, 1, 2);
        table.SetColumnSpan(hint, 2);
        table.Controls.Add(_subfolders, 1, 3);
        table.SetColumnSpan(_subfolders, 2);
        table.Controls.Add(buttons, 0, 4);
        table.SetColumnSpan(buttons, 3);
        Controls.Add(table);

        AcceptButton = ok;
        CancelButton = cancel;
    }

    public string Origin => _origin.Text.Trim().Trim('"');
    public string Pattern => _pattern.Text.Trim();
    public bool IncludeSubfolders => _subfolders.Checked;

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _pattern.Focus();
        _pattern.SelectAll();
    }

    private void Browse()
    {
        using var dlg = new FolderBrowserDialog { InitialDirectory = Directory.Exists(Origin) ? Origin : "", UseDescriptionForTitle = true, Description = "検索する場所" };
        if (dlg.ShowDialog(this) == DialogResult.OK) _origin.Text = dlg.SelectedPath;
    }

    private void Accept()
    {
        if (Pattern.Length == 0 || Pattern.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length == 0)
        {
            MessageBox.Show(this, "検索するファイル名を入力してください。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            _pattern.Focus();
            return;
        }
        if (!Directory.Exists(Origin))
        {
            MessageBox.Show(this, $"フォルダが見つかりません。\n{Origin}", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            _origin.Focus();
            return;
        }
        DialogResult = DialogResult.OK;
    }
}
