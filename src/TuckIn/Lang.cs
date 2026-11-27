global using static TuckIn.Lang;

using System.Globalization;

namespace TuckIn;

/// <summary>
/// The language of the user interface: Japanese or English, chosen once at startup.
/// Every text is written as <c>T("日本語", "English")</c> where it is used, so both stay side by side.
/// </summary>
internal static class Lang
{
    /// <summary>Values of <see cref="AppSettings.Language"/>.</summary>
    public const string Auto = "auto", Japanese = "ja", English = "en";

    public static bool IsJapanese { get; private set; } = true;

    /// <summary>Whether Windows shows Japanese to this user (before <see cref="Init"/> sets TuckIn's own language).</summary>
    public static bool WindowsIsJapanese { get; } = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ja";

    /// <summary>Picks the language: "ja", "en", or (anything else) the language of Windows.</summary>
    public static void Init(string? setting)
    {
        IsJapanese = setting switch
        {
            Japanese => true,
            English => false,
            _ => WindowsIsJapanese,
        };
        // .NET's own messages (in exceptions shown to the user) follow the same language.
        var culture = CultureInfo.GetCultureInfo(IsJapanese ? "ja-JP" : "en-US");
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        Thread.CurrentThread.CurrentUICulture = culture;
    }

    public static string T(string ja, string en) => IsJapanese ? ja : en;
}
