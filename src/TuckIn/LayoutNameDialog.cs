namespace TuckIn;

/// <summary>
/// Asks for the name to save the folder windows under (ウィンドウ → 配置 → 今の配置を保存).
/// The saved names are in the drop-down, so the user can pick one to save over it.
/// </summary>
internal sealed class LayoutNameDialog : Form
{
    private readonly ComboBox _name;

    public LayoutNameDialog(IReadOnlyList<string> existingNames, string suggested)
    {
        Text = T("今の配置を保存", "Save Current Layout");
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
            ColumnCount = 2,
            RowCount = 3,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(12),
            Dock = DockStyle.Fill,
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _name = new ComboBox { Width = 320, DropDownStyle = ComboBoxStyle.DropDown, Anchor = AnchorStyles.Left | AnchorStyles.Right };
        foreach (var name in existingNames) _name.Items.Add(name);
        _name.Text = suggested;

        var hint = new Label
        {
            Text = T("開いているフォルダのウィンドウの、フォルダと位置を保存します。\r\n保存してある名前を選ぶと、その配置を置き換えます。",
                     "Saves the folder windows that are open: their folders and positions.\r\nChoose a saved name to replace that layout."),
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(3, 0, 3, 8),
        };

        var ok = new Button { Text = T("保存", "Save"), AutoSize = true, MinimumSize = new Size(88, 0) };
        var cancel = new Button { Text = T("キャンセル", "Cancel"), AutoSize = true, MinimumSize = new Size(88, 0), DialogResult = DialogResult.Cancel };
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

        table.Controls.Add(new Label { Text = T("名前(&N):", "&Name:"), AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        table.Controls.Add(_name, 1, 0);
        table.Controls.Add(hint, 1, 1);
        table.Controls.Add(buttons, 0, 2);
        table.SetColumnSpan(buttons, 2);
        Controls.Add(table);

        AcceptButton = ok;
        CancelButton = cancel;
    }

    /// <summary>The name entered, once the dialog was accepted.</summary>
    public string LayoutName { get; private set; } = "";

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _name.Focus();
        _name.SelectAll();
    }

    private void Accept()
    {
        LayoutName = _name.Text.Trim();
        if (LayoutName.Length == 0)
        {
            MessageBox.Show(this, T("名前を入力してください。", "Enter a name."), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            _name.Focus();
            return;
        }
        DialogResult = DialogResult.OK;
    }
}
