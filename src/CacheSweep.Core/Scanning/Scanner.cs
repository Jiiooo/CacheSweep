using System.Text.RegularExpressions;
using CacheSweep.Core.Platform;
using CacheSweep.Core.Rules;

namespace CacheSweep.Core.Scanning;

/// <summary>Measures what each rule points at. Strictly read-only.</summary>
public sealed partial class Scanner(
    IFileSystem fileSystem,
    PathExpander expander,
    IRecycleBin recycleBin,
    TimeProvider? clock = null)
{
    private const int LargestFileCount = 10;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public Task<IReadOnlyList<RuleScanResult>> ScanAsync(
        IReadOnlyList<CleanupRule> rules,
        IProgress<ScanProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<RuleScanResult>>(() =>
        {
            var results = new List<RuleScanResult>(rules.Count);
            foreach (var rule in rules)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new ScanProgress(results.Count, rules.Count, rule, null));

                var result = Scan(rule, cancellationToken);
                results.Add(result);
                progress?.Report(new ScanProgress(results.Count, rules.Count, rule, result));
            }

            return results;
        }, cancellationToken);

    private RuleScanResult Scan(CleanupRule rule, CancellationToken cancellationToken)
    {
        if (rule.Action == CleanAction.EmptyRecycleBin)
        {
            var stats = recycleBin.Query();
            return stats is null
                ? new RuleScanResult { Rule = rule, SkippedCount = 1 }
                : new RuleScanResult { Rule = rule, TotalBytes = stats.Bytes, FileCount = stats.ItemCount };
        }

        var paths = rule.Paths
            .SelectMany(expander.Expand)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (rule.KeepNewest > 0)
            paths = DropNewest(paths, rule.KeepNewest);

        var tally = new Tally(_clock.GetUtcNow().UtcDateTime.AddDays(-rule.MinAgeDays), rule.MinAgeDays > 0);
        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (fileSystem.GetEntry(path))
            {
                case DirectoryInfo directory:
                    Walk(directory.FullName, rule.Pattern, tally, cancellationToken);
                    break;
                case FileInfo file:
                    tally.Add(file);
                    break;
            }
        }

        return new RuleScanResult
        {
            Rule = rule,
            Paths = paths,
            TotalBytes = tally.Bytes,
            FileCount = tally.Files,
            SkippedCount = tally.Skipped,
            LargestFiles = tally.Largest
                .UnorderedItems
                .Select(i => i.Element)
                .OrderByDescending(f => f.Bytes)
                .ToList()
        };
    }

    private void Walk(string root, string pattern, Tally tally, CancellationToken cancellationToken)
    {
        var pending = new Stack<string>();
        pending.Push(root);

        while (pending.TryPop(out var directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                // The pattern filters file names only; every folder is still visited.
                foreach (var entry in fileSystem.Enumerate(directory))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (entry is DirectoryInfo)
                        pending.Push(entry.FullName);
                    else if (entry is FileInfo file &&
                             (pattern == "*" || System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(pattern, file.Name)))
                        tally.Add(file);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                tally.Skipped++;
            }
        }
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

    private sealed class Tally(DateTime cutoff, bool filterByAge)
    {
        public long Bytes;
        public long Files;
        public int Skipped;
        public readonly PriorityQueue<FileEntry, long> Largest = new();

        public void Add(FileInfo file)
        {
            try
            {
                if (filterByAge && file.LastWriteTimeUtc >= cutoff)
                    return;

                var length = file.Length;
                Bytes += length;
                Files++;

                Largest.Enqueue(new FileEntry(file.FullName, length), length);
                if (Largest.Count > LargestFileCount)
                    Largest.Dequeue();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Skipped++;
            }
        }
    }
}
