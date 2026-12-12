using System.Globalization;
using System.Text.RegularExpressions;

namespace CacheSweep.Core.Updates;

/// <summary>A release version such as 1.6.0 or 1.7.0-rc.1. Anything that does not look like one is not parsed.</summary>
public sealed partial record ReleaseVersion(int Major, int Minor, int Patch, string? Prerelease) : IComparable<ReleaseVersion>
{
    [GeneratedRegex(@"^v?(\d{1,6})\.(\d{1,6})(?:\.(\d{1,6}))?(?:-([0-9A-Za-z][0-9A-Za-z.-]{0,40}))?(?:\+[0-9A-Za-z.-]{1,80})?$")]
    private static partial Regex Pattern();

    public bool IsPrerelease => Prerelease is not null;

    /// <summary>A local build that was not given a version.</summary>
    public bool IsUnversioned => Major == 0 && Minor == 0 && Patch == 0;

    /// <summary>Reads "v1.6.0", "1.6.0+abc" or "1.7.0-rc.1". Null for tags such as "runtime-0.30.0" and for garbage.</summary>
    public static ReleaseVersion? Parse(string? text)
    {
        if (text is null)
            return null;

        var match = Pattern().Match(text.Trim());
        if (!match.Success)
            return null;

        return new ReleaseVersion(
            int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture),
            int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture),
            match.Groups[3].Success ? int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture) : 0,
            match.Groups[4].Success ? match.Groups[4].Value : null);
    }

    /// <summary>Semantic-versioning order: a prerelease is older than the release it leads up to.</summary>
    public int CompareTo(ReleaseVersion? other)
    {
        if (other is null)
            return 1;

        var numeric = (Major, Minor, Patch).CompareTo((other.Major, other.Minor, other.Patch));
        if (numeric != 0)
            return numeric;

        return (Prerelease, other.Prerelease) switch
        {
            (null, null) => 0,
            (null, _) => 1,
            (_, null) => -1,
            _ => ComparePrerelease(Prerelease, other.Prerelease)
        };
    }

    private static int ComparePrerelease(string left, string right)
    {
        var a = left.Split('.');
        var b = right.Split('.');
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            var bothNumbers = int.TryParse(a[i], NumberStyles.None, CultureInfo.InvariantCulture, out var x)
                              & int.TryParse(b[i], NumberStyles.None, CultureInfo.InvariantCulture, out var y);
            var result = bothNumbers ? x.CompareTo(y) : string.CompareOrdinal(a[i], b[i]);
            if (result != 0)
                return Math.Sign(result);
        }

        return a.Length.CompareTo(b.Length);
    }

    public override string ToString() =>
        $"{Major}.{Minor}.{Patch}" + (Prerelease is null ? "" : "-" + Prerelease);
}
