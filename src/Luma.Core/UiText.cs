using System.Globalization;

namespace Luma.Core;

/// <summary>Use the Windows display language, independent of regional formats.</summary>
public static class UiText
{
    public static bool IsChinese => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh";
    public static string LanguageTag => IsChinese ? "zh-CN" : "en-US";
    public static string Pick(string english, string chinese) => IsChinese ? chinese : english;

    // Run before creating any XAML controls. Keep CurrentCulture intact for dates,
    // sorting and numbers. No saved preference to go stale after a Windows change.
    public static void Initialize()
    {
        var language = LanguageTag;
        var test = Environment.GetEnvironmentVariable("LUMAPLAYER_TEST_LANGUAGE");
        if (StartupLog.Diagnostic && test is "en-US" or "zh-CN")
            language = test;
        var culture = CultureInfo.GetCultureInfo(language);
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }
}
