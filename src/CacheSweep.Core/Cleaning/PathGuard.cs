namespace CacheSweep.Core.Cleaning;

/// <summary>Folders the guard protects. Null or empty entries are ignored.</summary>
public sealed record ProtectedFolders
{
    public string? Windows { get; init; }
    public string? UserProfile { get; init; }

    /// <summary>Folders protected together with everything inside them.</summary>
    public IReadOnlyList<string?> Subtrees { get; init; } = [];

    public static ProtectedFolders FromSystem()
    {
        // DoNotVerify: a folder that does not exist yet must still be protected, not reported as "".
        static string Folder(Environment.SpecialFolder folder) =>
            Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);
        static string? Variable(string name) => Environment.GetEnvironmentVariable(name);

        var windows = Folder(Environment.SpecialFolder.Windows);
        var profile = Folder(Environment.SpecialFolder.UserProfile);

        var subtrees = new List<string?>
        {
            Path.Combine(windows, "System32"),
            Path.Combine(windows, "SysWOW64"),
            Folder(Environment.SpecialFolder.ProgramFiles),
            Folder(Environment.SpecialFolder.ProgramFilesX86),
            Variable("ProgramW6432"),
            Folder(Environment.SpecialFolder.MyDocuments),
            Folder(Environment.SpecialFolder.DesktopDirectory),
            Folder(Environment.SpecialFolder.MyPictures),
            Folder(Environment.SpecialFolder.MyVideos),
            Folder(Environment.SpecialFolder.MyMusic),
            Variable("OneDrive"),
            Variable("OneDriveConsumer"),
            Variable("OneDriveCommercial")
        };

        // The default locations stay protected even when a folder has been redirected.
        subtrees.AddRange(new[] { "Documents", "Desktop", "Pictures", "Videos", "Music", "OneDrive" }
            .Select(name => Path.Combine(profile, name)));

        return new ProtectedFolders { Windows = windows, UserProfile = profile, Subtrees = subtrees };
    }
}

/// <summary>
/// Hard deny list. Lives in code, not in rules.json, and must be consulted before every deletion.
/// </summary>
public sealed class PathGuard(ProtectedFolders folders)
{
    private readonly List<string> _subtrees = folders.Subtrees
        .Where(p => !string.IsNullOrWhiteSpace(p))
        .Select(p => Normalize(p!))
        .ToList();

    private readonly List<string> _exact = new[] { folders.Windows, folders.UserProfile }
        .Where(p => !string.IsNullOrWhiteSpace(p))
        .Select(p => Normalize(p!))
        .ToList();

    /// <param name="candidate">The file or folder about to be deleted.</param>
    /// <param name="ruleTarget">The expanded rule path the candidate came from.</param>
    /// <param name="allowTarget">True only when the rule target is itself a file.</param>
    public bool IsDeletionAllowed(string candidate, string ruleTarget, bool allowTarget = false)
    {
        if (!Path.IsPathFullyQualified(candidate) || !Path.IsPathFullyQualified(ruleTarget))
            return false;

        var path = Normalize(candidate);
        var target = Normalize(ruleTarget);

        if (!(IsInside(path, target) || (allowTarget && Same(path, target))))
            return false;

        // A protected target is refused as a whole: emptying the profile folder is as bad as removing it.
        return !IsProtected(path) && !IsProtected(target);
    }

    public bool IsProtected(string candidate)
    {
        var path = Normalize(candidate);

        if (Same(path, Normalize(Path.GetPathRoot(path)!)))
            return true;

        // Device paths and alternate spellings are refused rather than interpreted.
        if (path.StartsWith(@"\\", StringComparison.Ordinal))
            return true;

        if (path.Split('\\').Any(s => s.Equals(".git", StringComparison.OrdinalIgnoreCase)))
            return true;

        // A protected folder, or any parent of one, must never be removed.
        if (_exact.Concat(_subtrees).Any(p => Same(path, p) || IsInside(p, path)))
            return true;

        return _subtrees.Any(p => IsInside(path, p));
    }

    // GetFullPath resolves "..", normalizes separators and drops trailing dots and spaces.
    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static bool IsInside(string path, string parent)
    {
        var prefix = Path.EndsInDirectorySeparator(parent) ? parent : parent + Path.DirectorySeparatorChar;
        return path.Length > prefix.Length && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }
}
