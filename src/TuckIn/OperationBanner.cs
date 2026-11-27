namespace TuckIn;

/// <summary>
/// A strip above a folder window's list that shows a copy, move or delete involving that folder:
/// what is happening, how far it is, and a button that brings Windows' own progress window forward.
/// </summary>
internal sealed class OperationBanner : Panel
{
    private static readonly Color RunningBack = Color.FromArgb(0xE6, 0xF1, 0xFB);
    private static readonly Color WaitingBack = Color.FromArgb(0xFA, 0xEE, 0xDA);
    private static readonly Color DoneBack = Color.FromArgb(0xEA, 0xF3, 0xDE);
    private static readonly Color FailedBack = Color.FromArgb(0xFC, 0xEB, 0xEB);

    private readonly Label _text;
    private readonly ProgressBar _bar;
    private readonly Button _show;

    public OperationBanner(RunningOperation operation)
    {
        Operation = operation;
        Dock = DockStyle.Top;
        Height = LogicalToDeviceUnits(30);
        Padding = new Padding(LogicalToDeviceUnits(6), LogicalToDeviceUnits(3), LogicalToDeviceUnits(6), LogicalToDeviceUnits(3));

        _text = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        _bar = new ProgressBar { Dock = DockStyle.Right, Width = LogicalToDeviceUnits(140), Minimum = 0, Maximum = 100 };
        _show = new Button { Dock = DockStyle.Right, Text = T("表示", "Show"), AutoSize = true, Margin = Padding.Empty };
        _show.Click += (_, _) => Operation.BringWindowsDialogToFront();
        var gap = new Panel { Dock = DockStyle.Right, Width = LogicalToDeviceUnits(8) };

        Controls.Add(_text);
        Controls.Add(gap);
        Controls.Add(_bar);
        Controls.Add(_show);
        UpdateView();
    }

    public RunningOperation Operation { get; }

    public void UpdateView()
    {
        var op = Operation;
        _text.Text = op.Description;
        BackColor = op.State switch
        {
            OperationState.Running => RunningBack,
            OperationState.Waiting => WaitingBack,
            OperationState.Completed => DoneBack,
            _ => FailedBack,
        };
        _bar.Visible = op.IsActive;
        _show.Visible = op.IsActive;
        if (op.IsActive)
        {
            if (op.Percent < 0)
            {
                _bar.Style = ProgressBarStyle.Marquee;
            }
            else
            {
                _bar.Style = ProgressBarStyle.Continuous;
                _bar.Value = op.Percent;
            }
        }
    }
}
