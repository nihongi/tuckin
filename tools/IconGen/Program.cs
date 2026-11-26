// Generates every TuckIn icon file from one definition of the artwork (design A-1:
// a sheet tucked into a teal folder).
//
//   dotnet run --project tools/IconGen -- assets
//
// writes into the given folder:
//   TuckIn.svg            the master artwork
//   TuckIn.ico            exe / window icon, 16 to 256 px
//   msix/*.png            images for the MSIX package manifest
//   preview.png           all sizes side by side on light and dark backgrounds

using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Text;

string outDir = Path.GetFullPath(args.Length > 0 ? args[0] : "assets");
Directory.CreateDirectory(outDir);
string msixDir = Path.Combine(outDir, "msix");
Directory.CreateDirectory(msixDir);

File.WriteAllText(Path.Combine(outDir, "TuckIn.svg"), Art.ToSvg(), new UTF8Encoding(false));

int[] icoSizes = { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 };
IconFile.Write(Path.Combine(outDir, "TuckIn.ico"), icoSizes.Select(s => Art.Render(s, s, s)).ToList());

// MSIX images. Square44x44Logo is the app icon in the taskbar and Start; the tiles and store logo
// show the same artwork with some room around it.
foreach (int t in new[] { 16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256 })
{
    using var bmp = Art.Render(t, t, t);
    bmp.Save(Path.Combine(msixDir, $"Square44x44Logo.targetsize-{t}.png"), ImageFormat.Png);
    bmp.Save(Path.Combine(msixDir, $"Square44x44Logo.targetsize-{t}_altform-unplated.png"), ImageFormat.Png);
    bmp.Save(Path.Combine(msixDir, $"Square44x44Logo.targetsize-{t}_altform-lightunplated.png"), ImageFormat.Png);
}
foreach (int scale in new[] { 100, 125, 150, 200, 400 })
{
    SaveScaled(msixDir, "Square44x44Logo", scale, 44, 44, 1.0);
    SaveScaled(msixDir, "Square150x150Logo", scale, 150, 150, 0.6);
    SaveScaled(msixDir, "Wide310x150Logo", scale, 310, 150, 0.6);
    SaveScaled(msixDir, "StoreLogo", scale, 50, 50, 1.0);
}

using (var preview = Preview.Render())
    preview.Save(Path.Combine(outDir, "preview.png"), ImageFormat.Png);
using (var zoom = Preview.RenderSmallZoomed())
    zoom.Save(Path.Combine(outDir, "preview-small.png"), ImageFormat.Png);

Console.WriteLine($"Wrote icons to {outDir}");

static void SaveScaled(string dir, string name, int scale, int w, int h, double artFraction)
{
    int width = (int)Math.Round(w * scale / 100.0);
    int height = (int)Math.Round(h * scale / 100.0);
    int art = (int)Math.Round(Math.Min(width, height) * artFraction);
    using var bmp = Art.Render(width, height, art);
    bmp.Save(Path.Combine(dir, $"{name}.scale-{scale}.png"), ImageFormat.Png);
}

/// <summary>The artwork, drawn on a 64 × 64 grid.</summary>
internal static class Art
{
    private static readonly Color FolderBack = ColorTranslator.FromHtml("#085041");
    private static readonly Color FolderFront = ColorTranslator.FromHtml("#1D9E75");
    private static readonly Color Sheet = ColorTranslator.FromHtml("#FFFFFF");
    private static readonly Color SheetEdge = ColorTranslator.FromHtml("#5F5E5A");
    private static readonly Color SheetLine = ColorTranslator.FromHtml("#B4B2A9");

    private const float SheetStroke = 1.5f;

    // Front pocket of the folder: straight top, slightly narrowing sides, rounded bottom corners.
    private const string FrontPath = "M4 27 H60 L57 51 C56.6 53.8 54.8 56 52 56 H12 C9.2 56 7.4 53.8 7 51 Z";

    public static string ToSvg()
    {
        static string H(Color c) => "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
        var sb = new StringBuilder();
        sb.AppendLine("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 64 64\" width=\"256\" height=\"256\">");
        sb.AppendLine("  <title>TuckIn</title>");
        sb.AppendLine($"  <rect x=\"8\" y=\"10\" width=\"20\" height=\"10\" rx=\"3\" fill=\"{H(FolderBack)}\"/>");
        sb.AppendLine($"  <rect x=\"8\" y=\"14\" width=\"48\" height=\"41\" rx=\"5\" fill=\"{H(FolderBack)}\"/>");
        sb.AppendLine($"  <rect x=\"17\" y=\"5\" width=\"30\" height=\"36\" rx=\"2.5\" fill=\"{H(Sheet)}\" stroke=\"{H(SheetEdge)}\" stroke-width=\"{SheetStroke.ToString(CultureInfo.InvariantCulture)}\"/>");
        sb.AppendLine($"  <rect x=\"22\" y=\"12\" width=\"20\" height=\"3\" rx=\"1.5\" fill=\"{H(SheetLine)}\"/>");
        sb.AppendLine($"  <rect x=\"22\" y=\"19\" width=\"16\" height=\"3\" rx=\"1.5\" fill=\"{H(SheetLine)}\"/>");
        sb.AppendLine($"  <path d=\"{FrontPath}\" fill=\"{H(FolderFront)}\"/>");
        sb.AppendLine("</svg>");
        return sb.ToString();
    }

    /// <summary>Draws the artwork <paramref name="artSize"/> px wide, centred on a transparent canvas.</summary>
    public static Bitmap Render(int width, int height, int artSize)
    {
        var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        g.Clear(Color.Transparent);
        float s = artSize / 64f;
        g.TranslateTransform((width - artSize) / 2f, (height - artSize) / 2f);
        g.ScaleTransform(s, s);
        Draw(g, artSize);
        return bmp;
    }

    private static void Draw(Graphics g, int px)
    {
        using var back = new SolidBrush(FolderBack);
        FillRound(g, back, 8, 10, 20, 10, 3);
        FillRound(g, back, 8, 14, 48, 41, 5); // narrower than the pocket so its corners stay hidden

        using (var sheet = new SolidBrush(Sheet)) FillRound(g, sheet, 17, 5, 30, 36, 2.5f);
        // Keep the sheet's edge at least one device pixel wide so it survives at 16 px.
        float stroke = Math.Max(SheetStroke, 64f / px);
        using (var edge = new Pen(SheetEdge, stroke)) DrawRound(g, edge, 17, 5, 30, 36, 2.5f);

        // The text lines on the sheet only blur into grey below 32 px; leave them out there.
        if (px >= 32)
        {
            using var line = new SolidBrush(SheetLine);
            FillRound(g, line, 22, 12, 20, 3, 1.5f);
            FillRound(g, line, 22, 19, 16, 3, 1.5f);
        }

        using var front = new SolidBrush(FolderFront);
        using var path = new GraphicsPath();
        path.AddLine(4, 27, 60, 27);
        path.AddLine(60, 27, 57, 51);
        path.AddBezier(57, 51, 56.6f, 53.8f, 54.8f, 56, 52, 56);
        path.AddLine(52, 56, 12, 56);
        path.AddBezier(12, 56, 9.2f, 56, 7.4f, 53.8f, 7, 51);
        path.CloseFigure();
        g.FillPath(front, path);
    }

    private static GraphicsPath RoundRect(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath();
        float d = r * 2;
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    private static void FillRound(Graphics g, Brush b, float x, float y, float w, float h, float r)
    {
        using var p = RoundRect(x, y, w, h, r);
        g.FillPath(b, p);
    }

    private static void DrawRound(Graphics g, Pen pen, float x, float y, float w, float h, float r)
    {
        using var p = RoundRect(x, y, w, h, r);
        g.DrawPath(pen, p);
    }
}

/// <summary>Writes a multi-size .ico: 32-bit bitmaps up to 64 px, PNG frames above.</summary>
internal static class IconFile
{
    public static void Write(string path, List<Bitmap> images)
    {
        var frames = images.Select(img => img.Width >= 128 ? Png(img) : Dib(img)).ToList();
        using var fs = File.Create(path);
        using var w = new BinaryWriter(fs);
        w.Write((ushort)0);
        w.Write((ushort)1);
        w.Write((ushort)images.Count);
        int offset = 6 + 16 * images.Count;
        for (int i = 0; i < images.Count; i++)
        {
            int size = images[i].Width;
            w.Write((byte)(size >= 256 ? 0 : size));
            w.Write((byte)(size >= 256 ? 0 : size));
            w.Write((byte)0);
            w.Write((byte)0);
            w.Write((ushort)1);
            w.Write((ushort)32);
            w.Write(frames[i].Length);
            w.Write(offset);
            offset += frames[i].Length;
        }
        foreach (var f in frames) w.Write(f);
        foreach (var img in images) img.Dispose();
    }

    private static byte[] Png(Bitmap img)
    {
        using var ms = new MemoryStream();
        img.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    private static byte[] Dib(Bitmap img)
    {
        int n = img.Width;
        int maskStride = ((n + 31) / 32) * 4;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(40);
        w.Write(n);
        w.Write(n * 2); // colour rows + mask rows
        w.Write((ushort)1);
        w.Write((ushort)32);
        w.Write(0);
        w.Write(n * n * 4 + maskStride * n);
        w.Write(0);
        w.Write(0);
        w.Write(0);
        w.Write(0);

        var data = img.LockBits(new Rectangle(0, 0, n, n), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[n * 4];
            for (int y = n - 1; y >= 0; y--) // bottom-up
            {
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                w.Write(row);
            }
        }
        finally
        {
            img.UnlockBits(data);
        }
        w.Write(new byte[maskStride * n]); // AND mask unused: transparency comes from alpha
        return ms.ToArray();
    }
}

/// <summary>A sheet showing every icon size on light and dark backgrounds, for review.</summary>
internal static class Preview
{
    public static Bitmap Render()
    {
        int[] sizes = { 256, 128, 64, 48, 32, 24, 20, 16 };
        int pad = 16;
        int width = sizes.Sum() + pad * (sizes.Length + 1);
        int rowH = 256 + pad * 2;
        var bmp = new Bitmap(width, rowH * 2, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        using (var dark = new SolidBrush(ColorTranslator.FromHtml("#2C2C2A"))) g.FillRectangle(dark, 0, rowH, width, rowH);
        for (int row = 0; row < 2; row++)
        {
            int x = pad;
            foreach (int s in sizes)
            {
                using var icon = Art.Render(s, s, s);
                g.DrawImageUnscaled(icon, x, row * rowH + pad + (256 - s));
                x += s + pad;
            }
        }
        return bmp;
    }

    /// <summary>The small sizes magnified 8× pixel for pixel, to judge how they read in the taskbar.</summary>
    public static Bitmap RenderSmallZoomed()
    {
        int[] sizes = { 16, 20, 24, 32, 48 };
        const int zoom = 8, pad = 12;
        int width = sizes.Sum() * zoom + pad * (sizes.Length + 1);
        int rowH = 48 * zoom + pad * 2;
        var bmp = new Bitmap(width, rowH * 2, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        using (var dark = new SolidBrush(ColorTranslator.FromHtml("#2C2C2A"))) g.FillRectangle(dark, 0, rowH, width, rowH);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        for (int row = 0; row < 2; row++)
        {
            int x = pad;
            foreach (int s in sizes)
            {
                using var icon = Art.Render(s, s, s);
                g.DrawImage(icon, x, row * rowH + pad, s * zoom, s * zoom);
                x += s * zoom + pad;
            }
        }
        return bmp;
    }
}
