using CacheSweep.Core.Rules;

namespace CacheSweep.Core.Cleaning;

public sealed record SkippedItem(string Path, string Reason);

public sealed record RuleCleanResult
{
    public required CleanupRule Rule { get; init; }
    public long RemovedFiles { get; init; }
    public long RemovedBytes { get; init; }
    public long SkippedCount { get; init; }

    /// <summary>The first skipped items, for the log. <see cref="SkippedCount"/> has the real total.</summary>
    public IReadOnlyList<SkippedItem> Skipped { get; init; } = [];
}

public sealed record CleanReport(IReadOnlyList<RuleCleanResult> Rules, bool Cancelled)
{
    public long RemovedFiles => Rules.Sum(r => r.RemovedFiles);
    public long RemovedBytes => Rules.Sum(r => r.RemovedBytes);
    public long SkippedCount => Rules.Sum(r => r.SkippedCount);
}

/// <param name="RemovedBytes">Bytes removed so far, across all rules.</param>
public sealed record CleanProgress(CleanupRule Rule, int Index, int Total, long RemovedBytes);
