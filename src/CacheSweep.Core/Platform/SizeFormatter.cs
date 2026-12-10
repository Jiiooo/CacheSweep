using System.Globalization;

namespace CacheSweep.Core.Platform;

/// <summary>Decimal units (1 KB = 1000 bytes) with one decimal place.</summary>
public static class SizeFormatter
{
    private static readonly string[] Units = ["KB", "MB", "GB", "TB"];

    public static string Format(long bytes, CultureInfo culture)
    {
        var value = bytes / 1000.0;
        var unit = 0;
        while (Math.Round(value, 1) >= 1000 && unit < Units.Length - 1)
        {
            value /= 1000;
            unit++;
        }

        return string.Create(culture, $"{value:0.0} {Units[unit]}");
    }
}
