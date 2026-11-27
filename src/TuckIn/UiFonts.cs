namespace TuckIn;

internal static class UiFonts
{
    /// <summary>
    /// Monospace font for the folder tree and file lists: MS Gothic, which also has Japanese
    /// characters; Consolas where it is not installed (it is optional on Windows in other languages).
    /// </summary>
    public static Font List { get; } = CreateList();

    private static Font CreateList()
    {
        var font = new Font("MS Gothic", 9f);
        if (font.Name == "MS Gothic") return font;
        font.Dispose();
        return new Font("Consolas", 9f);
    }
}
