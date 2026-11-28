namespace TuckIn;

/// <summary>
/// Asks for a network computer to show in the folder tree: its name, a path on it, or a shortcut to it
/// dropped on the box (such as one made from File Explorer's Network).
/// </summary>
internal sealed class NetworkComputerDialog : Form
{
    private readonly TextBox _name;

    public NetworkComputerDialog()
    {
        Text = T("ネットワークのコンピューターを追加", "Add a Network Computer");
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

        _name = new TextBox { Width = 360, Anchor = AnchorStyles.Left | AnchorStyles.Right, AllowDrop = true };
        _name.DragEnter += (_, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Link : DragDropEffects.None;
        _name.DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) _name.Text = Shell.ShortcutTarget(files[0]) ?? files[0];
        };

        var hint = new Label
        {
            Text = T("例: NAS　\\\\192.168.1.10　\\\\PC-NAME\\共有\r\nコンピューターへのショートカットを、この欄にドロップすることもできます。",
                     "Examples: NAS   \\\\192.168.1.10   \\\\PC-NAME\\share\r\nYou can also drop a shortcut to the computer on this box."),
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(3, 0, 3, 8),
        };

        var ok = new Button { Text = T("追加", "Add"), AutoSize = true, MinimumSize = new Size(88, 0) };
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

        table.Controls.Add(new Label { Text = T("コンピューター名(&N):", "Computer &name:"), AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        table.Controls.Add(_name, 1, 0);
        table.Controls.Add(hint, 1, 1);
        table.Controls.Add(buttons, 0, 2);
        table.SetColumnSpan(buttons, 2);
        Controls.Add(table);

        AcceptButton = ok;
        CancelButton = cancel;
    }

    /// <summary>\\NAME of the computer entered, once the dialog was accepted.</summary>
    public string? Computer { get; private set; }

    private void Accept()
    {
        Computer = Network.ParseComputer(_name.Text);
        if (Computer == null)
        {
            MessageBox.Show(this, T("コンピューター名を入力してください。", "Enter the name of a computer."), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            _name.Focus();
            return;
        }
        DialogResult = DialogResult.OK;
    }
}
