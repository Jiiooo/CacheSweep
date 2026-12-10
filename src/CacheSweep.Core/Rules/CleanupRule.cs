namespace CacheSweep.Core.Rules;

public enum Safety
{
    Safe,
    Caution,
    ReviewOnly,
    Info
}

public enum CleanAction
{
    None,
    Delete,
    RecycleBin,
    EmptyRecycleBin
}

/// <summary>One detectable location, as defined in rules.json.</summary>
public sealed record CleanupRule
{
    public string Id { get; init; } = "";
    public LocalizedText Category { get; init; } = LocalizedText.Empty;
    public LocalizedText Name { get; init; } = LocalizedText.Empty;
    public IReadOnlyList<string> Paths { get; init; } = [];
    public string Pattern { get; init; } = "*";
    public Safety Safety { get; init; } = Safety.ReviewOnly;
    public CleanAction Action { get; init; } = CleanAction.None;
    public bool RequiresAdmin { get; init; }
    public int MinAgeDays { get; init; }

    /// <summary>Number of newest versions among the matched paths to leave alone (0 = none).</summary>
    public int KeepNewest { get; init; }

    public LocalizedText Description { get; init; } = LocalizedText.Empty;
    public LocalizedText Consequence { get; init; } = LocalizedText.Empty;
}
