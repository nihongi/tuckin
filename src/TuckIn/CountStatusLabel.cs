namespace TuckIn;

/// <summary>
/// Folders and files counted apart: the selected ones, or all in the list when nothing is selected.
/// </summary>
internal readonly record struct ItemCounts(int Folders, int Files, bool Selected);

/// <summary>
/// The status bar's count part, short with icons: [folder] 6個 [file] 60個, and "を選択" after
/// the counts of a selection.
/// </summary>
internal sealed class CountStatusLabel : ToolStripStatusLabel
{
    private ItemCounts? _counts;

    public CountStatusLabel()
    {
        Available = false;
        TextAlign = ContentAlignment.MiddleLeft;
    }

    public void SetCounts(ItemCounts? counts)
    {
        if (counts == _counts) return;
        _counts = counts;
        Available = counts != null;
        string text = counts is { } c ? Fmt.CountsText(c) : "";
        ToolTipText = AccessibleName = text;
        Owner?.PerformLayout();
        Invalidate();
    }

    private int LogicalToDevice(int value) => Owner?.LogicalToDeviceUnits(value) ?? value;

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;

    private int Inset => LogicalToDevice(3);     // from the window's edge
    private int IconSize => LogicalToDevice(16);
    private int IconGap => LogicalToDevice(3);   // between an icon and its count
    private int PartGap => LogicalToDevice(10);  // between the folder part and the file part

    private string[] Texts(ItemCounts c)
    {
        var texts = new List<string> { Fmt.IconCount(c.Folders), Fmt.IconCount(c.Files) };
        if (c.Selected) texts.Add(T("を選択", " selected"));
        return texts.ToArray();
    }

    public override Size GetPreferredSize(Size constrainingSize)
    {
        var size = base.GetPreferredSize(constrainingSize);
        if (_counts is not { } c) return size;
        var t = Texts(c);
        int width = Padding.Horizontal + Inset + 2 * (IconSize + IconGap) + PartGap;
        foreach (var s in t) width += TextRenderer.MeasureText(s, Font, Size.Empty, Flags).Width;
        return new Size(width + PartGap, Math.Max(size.Height, IconSize + Padding.Vertical));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e); // background (the label has no text or image of its own)
        if (_counts is not { } c) return;
        var t = Texts(c);
        var g = e.Graphics;
        var area = ContentRectangle;
        int x = area.Left + Inset;
        int iconTop = area.Top + (area.Height - IconSize) / 2;
        Color color = Enabled ? ForeColor : SystemColors.GrayText;

        void Draw(Icon? icon, string text)
        {
            if (icon != null) g.DrawIcon(icon, new Rectangle(x, iconTop, IconSize, IconSize));
            x += IconSize + IconGap;
            DrawText(text);
        }
        void DrawText(string text)
        {
            int w = TextRenderer.MeasureText(g, text, Font, Size.Empty, Flags).Width;
            TextRenderer.DrawText(g, text, Font, new Rectangle(x, area.Top, w + 1, area.Height), color, Flags);
            x += w;
        }

        // Any folder or file name works: these look up the plain folder icon and the plain file icon.
        Draw(IconCache.Shared.Get("folder", isDirectory: true), t[0]);
        x += PartGap;
        Draw(IconCache.Shared.Get("file", isDirectory: false), t[1]);
        if (t.Length > 2) DrawText(t[2]);
    }
}
