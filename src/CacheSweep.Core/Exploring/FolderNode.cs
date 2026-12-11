namespace CacheSweep.Core.Exploring;

/// <summary>A folder and the total size of everything inside it.</summary>
public sealed class FolderNode
{
    private readonly List<FolderNode> _children = [];

    internal FolderNode(string path, FolderNode? parent)
    {
        Path = path;
        Parent = parent;
    }

    public string Path { get; }
    public FolderNode? Parent { get; }

    /// <summary>The folder name; a drive root keeps its full path.</summary>
    public string Name => System.IO.Path.GetFileName(Path) is { Length: > 0 } name ? name : Path;

    /// <summary>Size of all files in this folder and below.</summary>
    public long Bytes { get; internal set; }
    public long FileCount { get; internal set; }

    /// <summary>Size of the files directly in this folder.</summary>
    public long OwnBytes { get; internal set; }

    /// <summary>Folders or files here and below that could not be read, so the size may be too low.</summary>
    public int SkippedCount { get; internal set; }

    /// <summary>Direct subfolders, largest first once the scan has finished.</summary>
    public IReadOnlyList<FolderNode> Children => _children;

    internal void Add(FolderNode child) => _children.Add(child);

    internal void SortChildren() => _children.Sort((a, b) =>
        b.Bytes != a.Bytes
            ? b.Bytes.CompareTo(a.Bytes)
            : StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path));
}
