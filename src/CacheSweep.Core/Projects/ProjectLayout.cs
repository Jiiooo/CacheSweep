using System.IO.Enumeration;
using CacheSweep.Core.Platform;

namespace CacheSweep.Core.Projects;

/// <summary>What counts as a project and as a regenerable build folder. Read-only.</summary>
internal static class ProjectLayout
{
    private static readonly string[] DotNet = ["*.csproj", "*.vbproj", "*.fsproj"];
    private static readonly string[] Node = ["package.json"];
    private static readonly string[] Flutter = ["pubspec.yaml"];
    private static readonly string[] Gradle = ["build.gradle", "build.gradle.kts", "settings.gradle*"];
    private static readonly string[] Python = ["*.py", "requirements.txt", "pyproject.toml"];

    /// <summary>A folder name is a build folder only if its parent holds one of these files.</summary>
    private static readonly Dictionary<string, string[]> BuildFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        ["node_modules"] = Node,
        ["bin"] = DotNet,
        ["obj"] = DotNet,
        ["build"] = [.. Flutter, .. Gradle],
        [".dart_tool"] = Flutter,
        [".gradle"] = Gradle,
        ["dist"] = Node,
        [".next"] = Node,
        [".astro"] = Node,
        ["__pycache__"] = Python,
        [".venv"] = Python
    };

    // A loose script is not enough to make a folder the project that everything below belongs to.
    private static readonly string[] ProjectMarkers =
        [.. DotNet, "*.sln", .. Node, .. Flutter, .. Gradle, "requirements.txt", "pyproject.toml"];

    public static bool IsBuildFolder(string name, IEnumerable<FileSystemInfo> siblings) =>
        BuildFolders.TryGetValue(name, out var markers) && HasFile(siblings, markers);

    public static bool IsProject(IEnumerable<FileSystemInfo> entries) =>
        entries.Any(e => e is DirectoryInfo && IsGit(e.Name)) || HasFile(entries, ProjectMarkers);

    /// <summary>Never entered, whether or not it was detected as a build folder.</summary>
    public static bool IsClosed(string name) =>
        IsGit(name) ||
        name.Equals("node_modules", StringComparison.OrdinalIgnoreCase) ||
        name.Equals(".venv", StringComparison.OrdinalIgnoreCase);

    private static bool IsGit(string name) => name.Equals(".git", StringComparison.OrdinalIgnoreCase);

    private static bool HasFile(IEnumerable<FileSystemInfo> entries, string[] patterns) =>
        entries.Any(e => e is FileInfo &&
                         patterns.Any(p => FileSystemName.MatchesSimpleExpression(p, e.Name)));

    /// <summary>
    /// The latest write time of any file in the project. Build output and ".git" do not count, and
    /// links are not followed. A folder that cannot be read may hide recent work, so the project then
    /// counts as modified just now (<see cref="DateTime.MaxValue"/>) and is never treated as old.
    /// </summary>
    public static DateTime LastModifiedUtc(IFileSystem fileSystem, string project, CancellationToken token)
    {
        var latest = DateTime.MinValue;
        var pending = new Stack<string>();
        pending.Push(project);

        while (pending.TryPop(out var directory))
        {
            token.ThrowIfCancellationRequested();
            List<FileSystemInfo> entries;
            try
            {
                entries = fileSystem.Enumerate(directory).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return DateTime.MaxValue;
            }

            foreach (var entry in entries)
            {
                if (entry is FileInfo)
                {
                    if (entry.LastWriteTimeUtc > latest)
                        latest = entry.LastWriteTimeUtc;
                }
                else if (!IsClosed(entry.Name) && !IsBuildFolder(entry.Name, entries))
                {
                    pending.Push(entry.FullName);
                }
            }
        }

        return latest;
    }

    /// <summary>Children of a folder, without links. An unreadable folder counts as empty.</summary>
    public static List<FileSystemInfo> List(IFileSystem fileSystem, string directory)
    {
        try
        {
            return fileSystem.Enumerate(directory).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// Measures a build folder and looks for anything that forbids moving it as a whole. Links are
    /// counted as a blocker and never entered.
    /// </summary>
    public static (long Bytes, long Files, BuildFolderBlock Block) Inspect(
        IFileSystem fileSystem, string folder, CancellationToken token)
    {
        long bytes = 0, files = 0;
        var block = BuildFolderBlock.None;
        var pending = new Stack<string>();
        pending.Push(folder);

        while (pending.TryPop(out var directory))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                foreach (var entry in fileSystem.EnumerateAll(directory))
                {
                    if (IsGit(entry.Name))
                        block = BuildFolderBlock.ContainsGit;
                    else if (entry.FullName.Length >= WindowsRecycleBin.PathLimit)
                        block = BuildFolderBlock.PathTooLong;

                    if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        block = BuildFolderBlock.ContainsLink;
                    }
                    else if (entry is FileInfo file)
                    {
                        bytes += file.Length;
                        files++;
                    }
                    else
                    {
                        pending.Push(entry.FullName);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                block = BuildFolderBlock.Unreadable;
            }
        }

        return (bytes, files, block);
    }
}
