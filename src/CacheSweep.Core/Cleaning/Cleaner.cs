using CacheSweep.Core.Platform;
using CacheSweep.Core.Rules;
using CacheSweep.Core.Scanning;

namespace CacheSweep.Core.Cleaning;

/// <summary>
/// The only code that removes anything. Every single removal passes the deny list and the reparse
/// point check first. Locked or protected entries are skipped and counted, never forced.
/// </summary>
public sealed class Cleaner(
    IFileSystem fileSystem,
    PathExpander expander,
    IRecycleBin recycleBin,
    PathGuard guard,
    TimeProvider? clock = null)
{
    private const int MaxSkippedKept = 200;
    private const long ProgressIntervalMs = 100;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>Review-only and informational rules can never be cleaned, whatever their action says.</summary>
    public static bool CanClean(CleanupRule rule) =>
        rule.Safety is Safety.Safe or Safety.Caution &&
        rule.Action is CleanAction.Delete or CleanAction.RecycleBin or CleanAction.EmptyRecycleBin;

    /// <summary>Cancellation does not throw: the report says what was removed before it stopped.</summary>
    public Task<CleanReport> CleanAsync(
        IReadOnlyList<CleanupRule> rules,
        IProgress<CleanProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => Clean(rules, progress, cancellationToken), CancellationToken.None);

    private CleanReport Clean(
        IReadOnlyList<CleanupRule> rules,
        IProgress<CleanProgress>? progress,
        CancellationToken cancellationToken)
    {
        // The Recycle Bin is emptied first, so that files moved there by this run stay recoverable.
        var ordered = rules
            .Where(CanClean)
            .OrderByDescending(r => r.Action == CleanAction.EmptyRecycleBin)
            .ToList();

        var results = new List<RuleCleanResult>(ordered.Count);
        long removedBefore = 0;

        for (var i = 0; i < ordered.Count && !cancellationToken.IsCancellationRequested; i++)
        {
            var rule = ordered[i];
            var index = i;
            var offset = removedBefore;
            void Report(long bytes) => progress?.Report(new CleanProgress(rule, index, ordered.Count, offset + bytes));

            Report(0);
            var run = new Run(rule, new FileFilter(rule, _clock.GetUtcNow().UtcDateTime), Report, cancellationToken);

            if (rule.Action == CleanAction.EmptyRecycleBin)
                EmptyRecycleBin(run);
            else
                CleanTargets(run);

            Report(run.Bytes);
            removedBefore += run.Bytes;
            results.Add(run.ToResult());
        }

        return new CleanReport(results, cancellationToken.IsCancellationRequested);
    }

    private void EmptyRecycleBin(Run run)
    {
        var stats = recycleBin.Query();
        if (stats is { ItemCount: 0 })
            return;

        if (!recycleBin.Empty())
        {
            run.Skip("Recycle Bin", "Windows could not empty it");
            return;
        }

        run.Files = stats?.ItemCount ?? 0;
        run.Bytes = stats?.Bytes ?? 0;
    }

    private void CleanTargets(Run run)
    {
        foreach (var target in RuleTargets.Resolve(run.Rule, expander))
        {
            if (run.Token.IsCancellationRequested)
                return;

            switch (fileSystem.GetEntry(target))
            {
                case DirectoryInfo:
                    CleanDirectory(target, run);
                    break;
                case FileInfo:
                    RemoveFile(target, target, run);
                    break;
            }
        }
    }

    /// <summary>Deepest content first, then the folders left empty. The target folder itself stays.</summary>
    private void CleanDirectory(string target, Run run)
    {
        if (guard.IsProtected(target) || PassesThroughReparsePoint(target))
        {
            run.Skip(target, "protected location");
            return;
        }

        // Parents are listed before their children, so walking the list backwards is deepest first.
        // Write times are captured now, before removing files changes them.
        var folders = new List<(string Path, DateTime LastWriteUtc)> { (target, default) };
        var files = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < folders.Count; i++)
        {
            if (run.Token.IsCancellationRequested)
                return;

            var folder = folders[i].Path;
            var found = files[folder] = [];
            try
            {
                if (PassesThroughReparsePoint(folder))
                    continue;

                foreach (var entry in fileSystem.Enumerate(folder))
                {
                    if (entry is DirectoryInfo)
                        folders.Add((entry.FullName, entry.LastWriteTimeUtc));
                    else if (run.Filter.MatchesName(entry.Name))
                        found.Add(entry.FullName);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                run.Skip(folder, ex.Message);
            }
        }

        var emptied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = folders.Count - 1; i >= 0; i--)
        {
            var (folder, lastWriteUtc) = folders[i];
            foreach (var file in files.GetValueOrDefault(folder) ?? [])
            {
                if (run.Token.IsCancellationRequested)
                    return;

                if (RemoveFile(file, target, run))
                    emptied.Add(folder);
            }

            if (i == 0 || run.Token.IsCancellationRequested)
                continue;

            // With a name or age filter, an unrelated or freshly made empty folder is left alone.
            var wanted = emptied.Contains(folder) ||
                         (!run.Filter.FiltersByName && run.Filter.IsOldEnough(lastWriteUtc));
            if (wanted && RemoveEmptyFolder(folder, target))
                emptied.Add(Path.GetDirectoryName(folder)!);
        }
    }

    private bool RemoveFile(string path, string target, Run run)
    {
        try
        {
            // Looked up again right before removal, in case something changed since the listing.
            if (fileSystem.GetEntry(path) is not FileInfo file || !run.Filter.IsOldEnough(file.LastWriteTimeUtc))
                return false;

            if (!guard.IsDeletionAllowed(path, target, allowTarget: true) || PassesThroughReparsePoint(path))
            {
                run.Skip(path, "protected location");
                return false;
            }

            var length = file.Length;
            if (run.Rule.Action == CleanAction.Delete)
            {
                fileSystem.DeleteFile(path);
            }
            else if (!recycleBin.Move(path))
            {
                run.Skip(path, "could not be moved to the Recycle Bin");
                return false;
            }

            run.Removed(length);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            run.Skip(path, ex.Message);
            return false;
        }
    }

    private bool RemoveEmptyFolder(string path, string target)
    {
        try
        {
            if (!guard.IsDeletionAllowed(path, target) || PassesThroughReparsePoint(path))
                return false;

            // Non-recursive: a folder still holding a link or a skipped file stays.
            fileSystem.DeleteEmptyDirectory(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>True if the entry or any folder above it is a link, or cannot be checked.</summary>
    private bool PassesThroughReparsePoint(string path)
    {
        for (var current = path; Path.GetDirectoryName(current) is not null; current = Path.GetDirectoryName(current)!)
        {
            var entry = fileSystem.GetEntry(current);
            if (entry is null || (int)entry.Attributes == -1 || entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                return true;
        }

        return false;
    }

    /// <summary>Totals of the rule being cleaned.</summary>
    private sealed class Run(CleanupRule rule, FileFilter filter, Action<long> report, CancellationToken token)
    {
        private readonly List<SkippedItem> _skipped = [];
        private long _skippedCount;
        private long _lastReport = Environment.TickCount64;

        public CleanupRule Rule => rule;
        public FileFilter Filter => filter;
        public CancellationToken Token => token;
        public long Files;
        public long Bytes;

        public void Removed(long bytes)
        {
            Files++;
            Bytes += bytes;

            // Throttled so that thousands of small files do not flood the UI.
            if (Environment.TickCount64 - _lastReport >= ProgressIntervalMs)
            {
                _lastReport = Environment.TickCount64;
                report(Bytes);
            }
        }

        public void Skip(string path, string reason)
        {
            _skippedCount++;
            if (_skipped.Count < MaxSkippedKept)
                _skipped.Add(new SkippedItem(path, reason));
        }

        public RuleCleanResult ToResult() => new()
        {
            Rule = rule,
            RemovedFiles = Files,
            RemovedBytes = Bytes,
            SkippedCount = _skippedCount,
            Skipped = _skipped
        };
    }
}
