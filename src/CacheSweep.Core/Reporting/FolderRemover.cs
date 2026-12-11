using CacheSweep.Core.Cleaning;
using CacheSweep.Core.Platform;
using CacheSweep.Core.Projects;

namespace CacheSweep.Core.Reporting;

public enum FolderBlock
{
    None,
    Protected,

    /// <summary>Passwords, keys, app or system data that must not be removed by hand.</summary>
    Sensitive,
    ContainsLink,
    ContainsGit,
    PathTooLong,
    Unreadable,
    NoRecycleBin
}

public sealed record FolderCheck(FolderBlock Block, long Bytes = 0, long FileCount = 0);

/// <summary>
/// Moves one folder the user picked in the report to the Recycle Bin. It never deletes permanently,
/// works only inside the user profile, and nothing calls it without a click and a confirmation.
/// </summary>
public sealed class FolderRemover(
    IFileSystem fileSystem, IRecycleBin recycleBin, PathGuard guard, string userProfile)
{
    // Relative to the profile. These, everything inside them and every parent of them stay.
    private static readonly string[] SensitiveFolders =
    [
        @"AppData\Local\Microsoft", @"AppData\Roaming\Microsoft", @"AppData\LocalLow\Microsoft",
        @"AppData\Local\Packages", @"AppData\Local\Google\Chrome", @"AppData\Local\BraveSoftware",
        @"AppData\Local\Mozilla", @"AppData\Roaming\Mozilla", @"AppData\Roaming\Opera Software",
        @"AppData\Local\CacheSweep", @"AppData\Local\Docker", @"AppData\Local\wsl",
        ".ssh", ".gnupg", ".aws", ".azure", ".kube", "Downloads"
    ];

    private readonly string _profile = Normalize(userProfile);

    /// <summary>What the path alone rules out; cheap enough for every row.</summary>
    public FolderBlock CheckPath(string path)
    {
        // The guard refuses the profile itself as a target, so "inside it" is checked here.
        if (!Normalize(path).StartsWith(_profile + @"\", StringComparison.OrdinalIgnoreCase) || guard.IsProtected(path))
            return FolderBlock.Protected;

        var relative = Normalize(path)[(_profile.Length + 1)..] + @"\";
        return SensitiveFolders.Any(s => relative.StartsWith(s + @"\", StringComparison.OrdinalIgnoreCase)
                                         || (s + @"\").StartsWith(relative, StringComparison.OrdinalIgnoreCase))
            ? FolderBlock.Sensitive
            : FolderBlock.None;
    }

    /// <summary>Walks the folder as it is now. Read-only.</summary>
    public FolderCheck Check(string path, CancellationToken cancellationToken = default)
    {
        var block = CheckPath(path);
        if (block != FolderBlock.None)
            return new(block);

        // A link anywhere on the way would let the move act somewhere else.
        for (var current = Normalize(path); current.Length >= _profile.Length; current = Path.GetDirectoryName(current)!)
        {
            if (fileSystem.GetEntry(current) is not DirectoryInfo directory)
                return new(FolderBlock.Unreadable);
            if (directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
                return new(FolderBlock.ContainsLink);
        }

        if (!recycleBin.Supports(path))
            return new(FolderBlock.NoRecycleBin);

        var (bytes, files, inside) = ProjectLayout.Inspect(fileSystem, Normalize(path), cancellationToken);
        return new(inside switch
        {
            BuildFolderBlock.None => FolderBlock.None,
            BuildFolderBlock.ContainsLink => FolderBlock.ContainsLink,
            BuildFolderBlock.ContainsGit => FolderBlock.ContainsGit,
            BuildFolderBlock.PathTooLong => FolderBlock.PathTooLong,
            _ => FolderBlock.Unreadable
        }, bytes, files);
    }

    /// <summary>Checks again, then moves. False when the folder is still there.</summary>
    public bool Move(string path) =>
        Check(path).Block == FolderBlock.None && recycleBin.Move(Normalize(path));

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
