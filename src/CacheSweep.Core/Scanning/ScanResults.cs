using CacheSweep.Core.Rules;

namespace CacheSweep.Core.Scanning;

public sealed record FileEntry(string Path, long Bytes);

public sealed record RuleScanResult
{
    public required CleanupRule Rule { get; init; }
    public long TotalBytes { get; init; }
    public long FileCount { get; init; }

    /// <summary>The expanded files and folders that exist on this machine.</summary>
    public IReadOnlyList<string> Paths { get; init; } = [];

    /// <summary>Folders or files that could not be read.</summary>
    public int SkippedCount { get; init; }

    public IReadOnlyList<FileEntry> LargestFiles { get; init; } = [];

    public bool Found => Paths.Count > 0 || FileCount > 0;
}

/// <param name="Result">Null when the rule is about to be scanned, set once it has finished.</param>
public sealed record ScanProgress(int Completed, int Total, CleanupRule Rule, RuleScanResult? Result);
