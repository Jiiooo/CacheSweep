using System.Globalization;
using System.Resources;
using System.Windows.Markup;

namespace CacheSweep.App.Localization;

/// <summary>Access to Strings.resx from code.</summary>
public static class Text
{
    private static readonly ResourceManager Resources =
        new("CacheSweep.App.Localization.Strings", typeof(Text).Assembly);

    /// <summary>The UI is Indonesian for now, so numbers follow the same culture.</summary>
    public static CultureInfo Culture { get; } = CultureInfo.GetCultureInfo("id-ID");

    public static string Get(string key) => Resources.GetString(key, Culture) ?? key;

    public static string Format(string key, params object[] args) => string.Format(Culture, Get(key), args);
}

/// <summary>XAML usage: {loc:Loc Scan}</summary>
public sealed class LocExtension(string key) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => Text.Get(key);
}
