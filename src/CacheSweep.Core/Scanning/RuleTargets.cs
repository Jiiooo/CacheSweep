using System.IO.Enumeration;
using System.Text.RegularExpressions;
using CacheSweep.Core.Platform;
using CacheSweep.Core.Rules;

namespace CacheSweep.Core.Scanning;

/// <summary>The files and folders a rule points at. Shared by scanning and cleaning so they agree.</summary>
internal static partial class RuleTargets
{
    public static List<string> Resolve(CleanupRule rule, PathExpander expander)
    {
        var paths = rule.Paths
            .SelectMany(expander.Expand)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return rule.KeepNewest > 0 ? DropNewest(paths, rule.KeepNewest) : paths;
    }

    // "Newest" means the highest version number in the folder name; folders without one are never
    // treated as old, because there is nothing to compare them with.
    private static List<string> DropNewest(List<string> paths, int keep)
    {
        var versioned = paths
            .Select(p => (Path: p, Version: ParseVersion(System.IO.Path.GetFileName(p))))
            .Where(p => p.Version is not null)
            .ToList();

        var kept = versioned.Select(p => p.Version!).Distinct().OrderDescending().Take(keep).ToHashSet();
        return versioned.Where(p => !kept.Contains(p.Version!)).Select(p => p.Path).ToList();
    }

    private static Version? ParseVersion(string name)
    {
        var match = VersionPattern().Match(name);
        return match.Success && Version.TryParse(match.Value, out var version) ? version : null;
    }

    [GeneratedRegex(@"\d+(\.\d+){1,3}")]
    private static partial Regex VersionPattern();
}

/// <summary>The pattern and minAgeDays filters of a rule.</summary>
internal sealed class FileFilter(CleanupRule rule, DateTime utcNow)
{
    private readonly DateTime _cutoff = utcNow.AddDays(-rule.MinAgeDays);

    public bool FiltersByName => rule.Pattern != "*";

    /// <summary>The pattern filters file names only; every folder is still visited.</summary>
    public bool MatchesName(string name) =>
        !FiltersByName || FileSystemName.MatchesSimpleExpression(rule.Pattern, name);

    public bool IsOldEnough(DateTime lastWriteUtc) => rule.MinAgeDays <= 0 || lastWriteUtc < _cutoff;
}
