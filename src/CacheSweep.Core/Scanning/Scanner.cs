using CacheSweep.Core.Platform;
using CacheSweep.Core.Rules;

namespace CacheSweep.Core.Scanning;

/// <summary>Measures what each rule points at. Strictly read-only.</summary>
public sealed class Scanner(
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

        var paths = RuleTargets.Resolve(rule, expander);
        var tally = new Tally(new FileFilter(rule, _clock.GetUtcNow().UtcDateTime));
        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (fileSystem.GetEntry(path))
            {
                case DirectoryInfo directory:
                    Walk(directory.FullName, tally, cancellationToken);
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

    private void Walk(string root, Tally tally, CancellationToken cancellationToken)
    {
        var pending = new Stack<string>();
        pending.Push(root);

        while (pending.TryPop(out var directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                foreach (var entry in fileSystem.Enumerate(directory))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (entry is DirectoryInfo)
                        pending.Push(entry.FullName);
                    else if (entry is FileInfo file && tally.Filter.MatchesName(file.Name))
                        tally.Add(file);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                tally.Skipped++;
            }
        }
    }

    private sealed class Tally(FileFilter filter)
    {
        public FileFilter Filter => filter;
        public long Bytes;
        public long Files;
        public int Skipped;
        public readonly PriorityQueue<FileEntry, long> Largest = new();

        public void Add(FileInfo file)
        {
            try
            {
                if (!filter.IsOldEnough(file.LastWriteTimeUtc))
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
