using System.Windows.Forms.VisualStyles;

namespace TuckIn;

/// <summary>
/// The status bar's drive usage bar. It is drawn with the progress bar parts of the Windows theme, as File
/// Explorer draws its drive bars, rather than being a progress bar control: a progress bar is for work going on,
/// and Windows keeps a light running across it, which only distracts on a bar that shows how full a drive is.
/// </summary>
internal sealed class DriveUsageBar : ToolStripItem
{
    private const string ThemeClass = "PROGRESS";
    private const int PP_BAR = 1, PP_FILL = 5, PBFS_NORMAL = 1, PBFS_ERROR = 2;

    private static readonly Color PlainFill = Color.FromArgb(0x06, 0xB0, 0x25);
    private static readonly Color PlainWarningFill = Color.FromArgb(0xDA, 0x26, 0x26);

    private int _percent;
    private bool _warning;

    public DriveUsageBar() => AutoSize = false;

    /// <summary>How full the drive is, 0 to 100.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int Percent
    {
        get => _percent;
        set
        {
            value = Math.Clamp(value, 0, 100);
            if (value == _percent) return;
            _percent = value;
            Invalidate();
        }
    }

    /// <summary>Red rather than green: the drive is nearly full.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Warning
    {
        get => _warning;
        set
        {
            if (value == _warning) return;
            _warning = value;
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        var rect = new Rectangle(Point.Empty, Size);
        if (rect.Width <= 2 || rect.Height <= 2) return;

        var fillElement = VisualStyleElement.CreateElement(ThemeClass, PP_FILL, _warning ? PBFS_ERROR : PBFS_NORMAL);
        if (Application.RenderWithVisualStyles && !SystemInformation.HighContrast &&
            VisualStyleRenderer.IsElementDefined(VisualStyleElement.ProgressBar.Bar.Normal) &&
            VisualStyleRenderer.IsElementDefined(fillElement))
        {
            var bar = new VisualStyleRenderer(ThemeClass, PP_BAR, 0);
            bar.DrawBackground(g, rect);
            var content = bar.GetBackgroundContentRectangle(g, rect);
            int width = content.Width * _percent / 100;
            if (width > 0)
                new VisualStyleRenderer(fillElement).DrawBackground(g, new Rectangle(content.X, content.Y, width, content.Height));
            return;
        }

        // Without the theme (or in high contrast): a plain bar in the system's colors.
        bool contrast = SystemInformation.HighContrast;
        g.FillRectangle(SystemBrushes.Window, rect);
        var inner = Rectangle.Inflate(rect, -1, -1);
        int fill = inner.Width * _percent / 100;
        if (fill > 0)
        {
            using var brush = new SolidBrush(contrast ? SystemColors.Highlight : _warning ? PlainWarningFill : PlainFill);
            g.FillRectangle(brush, inner.X, inner.Y, fill, inner.Height);
        }
        g.DrawRectangle(contrast ? SystemPens.WindowText : SystemPens.ControlDark, rect.X, rect.Y, rect.Width - 1, rect.Height - 1);
    }
}
