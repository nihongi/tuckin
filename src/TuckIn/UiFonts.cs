namespace TuckIn;

internal static class UiFonts
{
    private const float Size = 9f;
    private const int EnglishLcid = 0x0409; // en-US

    /// <summary>
    /// Monospace font for the folder tree and file lists. In Japanese: MS Gothic, which also has the
    /// Japanese characters. In English: Consolas, because Japanese fonts draw "\" as "¥", so paths
    /// such as C:\Users would read C:¥Users (Windows fills in Japanese characters from another font).
    /// Whichever font is missing, the other is used.
    /// </summary>
    public static Font List { get; } = CreateList();

    private static Font CreateList()
    {
        var gothic = TryCreate("MS Gothic", Size);
        if (IsJapanese && gothic != null) return gothic;
        if (TryCreate("Consolas", Size) is not { } consolas) return gothic ?? new Font(FontFamily.GenericMonospace, Size);
        if (gothic == null) return consolas;

        // Consolas is a little wider than MS Gothic; make its characters as wide, so a window shows
        // as much of the list (with the dates) in English as in Japanese.
        float ratio = (float)CharWidth(gothic) / CharWidth(consolas);
        gothic.Dispose();
        if (ratio >= 1f) return consolas;
        consolas.Dispose();
        return new Font("Consolas", Math.Max(Size * ratio, 8f));
    }

    private static Font? TryCreate(string name, float size)
    {
        var font = new Font(name, size);
        // Compare the English name: with Japanese as the UI language, .NET names MS Gothic "ＭＳ ゴシック".
        // A missing font is replaced by another one, whose name differs.
        if (string.Equals(font.FontFamily.GetName(EnglishLcid), name, StringComparison.OrdinalIgnoreCase)) return font;
        font.Dispose();
        return null;
    }

    private static int CharWidth(Font font) =>
        Math.Max(1, TextRenderer.MeasureText(new string('0', 20), font, System.Drawing.Size.Empty, TextFormatFlags.NoPadding).Width);
}
