namespace CacheSweep.Core.Projects;

/// <summary>Why a detected build folder may not be moved.</summary>
public enum BuildFolderBlock
{
    None,
    /// <summary>On the hard deny list, outside its root, or reached through a link.</summary>
    Protected,
    ContainsLink,
    ContainsGit,
    /// <summary>Windows offers to delete such content permanently instead of recycling it.</summary>
    PathTooLong,
    /// <summary>The drive has no Recycle Bin, so removal would be permanent.</summary>
    NoRecycleBin,
    Unreadable
}

public sealed record BuildFolder
{
    public required string Path { get; init; }

    /// <summary>The folder the user picked, under which this one was found.</summary>
    public required string Root { get; init; }

    /// <summary>The outermost project holding this folder. Its files decide how old it is.</summary>
    public required string Project { get; init; }

    public DateTime LastModifiedUtc { get; init; }
    public long Bytes { get; init; }
    public long FileCount { get; init; }
    public BuildFolderBlock Block { get; init; }
}
