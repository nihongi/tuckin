namespace TuckIn;

/// <summary>
/// A text box laid over an item to edit its name in place (F2), shared by the file list and the
/// folder tree. Enter or leaving the box commits, Esc cancels. Names with characters Windows does
/// not allow are refused before anything is renamed.
/// (The TreeView's built-in label editing is not used: in WinForms on .NET 10 it can crash the
/// process when the edited node is removed afterwards.)
/// </summary>
internal sealed class InlineNameEditor
{
    private readonly Control _host;
    private readonly TextBox _box;
    private readonly string _original;
    private readonly Action<string> _onCommit;
    private bool _closing;
    private bool _closed;

    public event EventHandler? Closed;

    public InlineNameEditor(Control host, Rectangle bounds, Font font, string name, bool selectBaseName, Action<string> onCommit)
    {
        _host = host;
        _original = name;
        _onCommit = onCommit;
        _box = new TextBox
        {
            Font = font,
            BorderStyle = BorderStyle.FixedSingle,
            Text = name,
            Bounds = bounds,
        };
        _box.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = e.SuppressKeyPress = true;
                End(commit: true);
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.Handled = e.SuppressKeyPress = true;
                End(commit: false);
            }
        };
        // Finish after the focus change completes rather than inside it.
        _box.LostFocus += (_, _) =>
        {
            if (!_closing && !_closed) host.BeginInvoke(() => End(commit: true));
        };

        host.Controls.Add(_box);
        _box.BringToFront();
        _box.Focus();
        int dot = name.LastIndexOf('.');
        if (selectBaseName && dot > 0) _box.Select(0, dot);
        else _box.SelectAll();
    }

    public void End(bool commit)
    {
        if (_closing || _closed) return;
        // Spaces at the start and end are dropped, as File Explorer does (only ASCII spaces, as Windows: an ideographic
        // space stays); a name left as it was (" name") is not renamed just because it starts with a space.
        string newName = _box.Text.Trim(' ');
        bool changed = _box.Text != _original && newName.Length > 0 && newName != _original;

        if (commit && changed && newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            _closing = true;
            MessageBox.Show(_host.FindForm(), T("名前には次の文字は使えません:\n\\ / : * ? \" < > |", "A name cannot contain these characters:\n\\ / : * ? \" < > |"), T("名前の変更", "Rename"),
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            _closing = false;
            _box.Focus();
            return;
        }

        _closed = true;
        bool hadFocus = _box.Focused;
        _host.Controls.Remove(_box);
        _box.Dispose();
        if (hadFocus) _host.Focus();
        Closed?.Invoke(this, EventArgs.Empty);
        if (commit && changed) _onCommit(newName);
    }
}
