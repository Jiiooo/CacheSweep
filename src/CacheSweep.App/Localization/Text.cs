using System.ComponentModel;
using System.Globalization;
using System.Resources;
using System.Windows.Data;
using System.Windows.Markup;
using CacheSweep.Core;
using CacheSweep.Core.Rules;

namespace CacheSweep.App.Localization;

/// <summary>
/// Access to the string resources. Strings.resx is the neutral (Indonesian) file and
/// Strings.en.resx the English one. The language can change while the app runs.
/// </summary>
public sealed class Text : INotifyPropertyChanged
{
    private static readonly ResourceManager Resources =
        new("CacheSweep.App.Localization.Strings", typeof(Text).Assembly);

    private Text()
    {
    }

    /// <summary>What XAML binds to, through <see cref="LocExtension"/>.</summary>
    public static Text Instance { get; } = new();

    public static string Language { get; private set; } = AppLanguage.English;

    /// <summary>Numbers, sizes and dates follow the chosen language.</summary>
    public static CultureInfo Culture { get; private set; } = AppLanguage.CultureOf(AppLanguage.English);

    public static event Action? Changed;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string this[string key] => Get(key);

    public static void Use(string language)
    {
        Language = language;
        Culture = AppLanguage.CultureOf(language);

        // "Item[]" refreshes every indexer binding.
        Instance.PropertyChanged?.Invoke(Instance, new PropertyChangedEventArgs(Binding.IndexerName));
        Changed?.Invoke();
    }

    public static string Get(string key) => Resources.GetString(key, Culture) ?? key;

    public static string Format(string key, params object[] args) => string.Format(Culture, Get(key), args);

    public static string Of(LocalizedText text) => text.For(Language);
}

/// <summary>XAML usage: {loc:Loc Scan}</summary>
public sealed class LocExtension(string key) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new Binding($"[{key}]") { Source = Text.Instance, Mode = BindingMode.OneWay }.ProvideValue(serviceProvider);
}
