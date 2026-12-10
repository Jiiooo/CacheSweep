using System.Globalization;
using System.Windows.Data;

namespace CacheSweep.App.Converters;

/// <summary>Width minus a fixed amount, used to stretch group headers across the list.</summary>
public sealed class SubtractConverter : IValueConverter
{
    public static SubtractConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var amount = double.Parse((string)parameter!, CultureInfo.InvariantCulture);
        return Math.Max(0, (value as double? ?? 0) - amount);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
