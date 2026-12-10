using CacheSweep.Core.Cleaning;
using CacheSweep.Core.Platform;

namespace CacheSweep.Core.Projects;

/// <summary>Finds build folders of projects nobody has touched in a while. Strictly read-only.</summary>
public sealed class ProjectFinder(
    IFileSystem fileSystem,
    IRecycleBin recycleBin,
    PathGuard guard,
    TimeProvider? clock = null)
{
    public const int DefaultMinAgeDays = 30;

    /// <summary>At zero days, projects being worked on right now would be offered up.</summary>
    public const int MinimumAgeDays = 1;

    /// <summary>Rejects an age threshold below <see cref="MinimumAgeDays"/>.</summary>
    public static void ValidateMinAgeDays(int minAgeDays) =>
        ArgumentOutOfRangeException.ThrowIfLessThan(minAgeDays, MinimumAgeDays);

    private const long ProgressIntervalMs = 100;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <param name="progress">The folder currently being searched.</param>
    public Task<IReadOnlyList<BuildFolder>> FindAsync(
        IReadOnlyList<string> roots,
        int minAgeDays,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ValidateMinAgeDays(minAgeDays);
        return Task.Run<IReadOnlyList<BuildFolder>>(
            () => Find(roots, minAgeDays, progress, cancellationToken), cancellationToken);
    }

    private List<BuildFolder> Find(
        IReadOnlyList<string> roots, int minAgeDays, IProgress<string>? progress, CancellationToken token)
    {
        var cutoff = _clock.GetUtcNow().UtcDateTime.AddDays(-minAgeDays);
        var found = new Dictionary<string, BuildFolder>(StringComparer.OrdinalIgnoreCase);
        var ages = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        var lastReport = 0L;

        // Outer roots go first, so that overlapping picks use the wider (older or equal) project.
        foreach (var root in roots.Where(IsUsableRoot).Select(Normalize).OrderBy(r => r.Length))
        {
            var pending = new Stack<(string Path, string? Project)>();
            pending.Push((root, null));

            while (pending.TryPop(out var current))
            {
                token.ThrowIfCancellationRequested();
                if (Environment.TickCount64 - lastReport >= ProgressIntervalMs)
                {
                    lastReport = Environment.TickCount64;
                    progress?.Report(current.Path);
                }

                var entries = ProjectLayout.List(fileSystem, current.Path);
                var project = current.Project ?? (ProjectLayout.IsProject(entries) ? current.Path : null);

                foreach (var folder in entries.OfType<DirectoryInfo>())
                {
                    if (ProjectLayout.IsBuildFolder(folder.Name, entries))
                    {
                        var owner = project ?? current.Path;
                        if (!ages.TryGetValue(owner, out var modified))
                            ages[owner] = modified = ProjectLayout.LastModifiedUtc(fileSystem, owner, token);

                        if (modified < cutoff && !found.ContainsKey(folder.FullName))
                            found[folder.FullName] = Describe(folder.FullName, root, owner, modified, token);
                    }
                    else if (!IsOffLimits(folder.Name))
                    {
                        pending.Push((folder.FullName, project));
                    }
                }
            }
        }

        return found.Values.OrderByDescending(f => f.Bytes).ToList();
    }

    // Dot folders and AppData hold installed tools and editor extensions, not the user's projects.
    private static bool IsOffLimits(string name) =>
        name.StartsWith('.') ||
        ProjectLayout.IsClosed(name) ||
        name.Equals("AppData", StringComparison.OrdinalIgnoreCase);

    private BuildFolder Describe(string path, string root, string project, DateTime modified, CancellationToken token)
    {
        var (bytes, files, block) = ProjectLayout.Inspect(fileSystem, path, token);

        if (!guard.IsDeletionAllowed(path, root))
            block = BuildFolderBlock.Protected;
        else if (!recycleBin.Supports(path))
            block = BuildFolderBlock.NoRecycleBin;

        return new BuildFolder
        {
            Path = path,
            Root = root,
            Project = project,
            LastModifiedUtc = modified,
            Bytes = bytes,
            FileCount = files,
            Block = block
        };
    }

    // A root inside a dependency folder would offer up parts of installed packages.
    private bool IsUsableRoot(string root)
    {
        if (!Path.IsPathFullyQualified(root))
            return false;

        var full = Normalize(root);
        if (full.Split('\\').Any(ProjectLayout.IsClosed))
            return false;

        for (var current = full; Path.GetDirectoryName(current) is not null; current = Path.GetDirectoryName(current)!)
        {
            if (fileSystem.GetEntry(current) is not DirectoryInfo directory ||
                directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
                return false;
        }

        return true;
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
