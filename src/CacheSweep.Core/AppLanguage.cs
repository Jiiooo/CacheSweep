using System.Globalization;

namespace CacheSweep.Core;

/// <summary>The two UI languages and how the starting one is chosen.</summary>
public static class AppLanguage
{
    public const string English = "en";
    public const string Indonesian = "id";

    public static bool IsSupported(string? language) => language is English or Indonesian;

    /// <summary>
    /// The saved choice wins. Otherwise Indonesian when the Windows display language is Indonesian,
    /// and English for everything else.
    /// </summary>
    public static string Resolve(string? saved, CultureInfo windowsDisplayLanguage) =>
        IsSupported(saved) ? saved!
        : windowsDisplayLanguage.TwoLetterISOLanguageName == Indonesian ? Indonesian
        : English;

    /// <summary>Culture for numbers, sizes and dates.</summary>
    public static CultureInfo CultureOf(string language) =>
        CultureInfo.GetCultureInfo(language == Indonesian ? "id-ID" : "en-US");
}
