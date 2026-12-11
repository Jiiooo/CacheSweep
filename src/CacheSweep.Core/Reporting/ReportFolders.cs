using CacheSweep.Core.Exploring;
using CacheSweep.Core.Knowledge;

namespace CacheSweep.Core.Reporting;

public sealed record KnownReportFolder(FolderNode Folder, KnownFolder Known);

/// <summary>The large folders of a report that no cleanup rule already covers. It only reads the tree.</summary>
public sealed record ReportFolders(IReadOnlyList<KnownReportFolder> Known, IReadOnlyList<FolderNode> Unknown)
{
    public const long DefaultMinBytes = 500_000_000;
    public const int DefaultMaxUnknown = 10;

    /// <summary>
    /// Goes down while a subfolder is still large, so the report names the folder that takes the space
    /// and not its parents.
    /// </summary>
    /// <param name="rulePaths">Paths the cleanup rules found; they are reported by their rules.</param>
    public static ReportFolders Pick(
        FolderNode root, KnowledgeIndex knowledge, IEnumerable<string> rulePaths,
        long minBytes = DefaultMinBytes, int maxUnknown = DefaultMaxUnknown)
    {
        var covered = rulePaths.Select(Path.TrimEndingDirectorySeparator)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var known = new List<KnownReportFolder>();
        var unknown = new List<FolderNode>();
        var pending = new Stack<FolderNode>(root.Children);

        while (pending.TryPop(out var folder))
        {
            if (folder.Bytes < minBytes || covered.Contains(folder.Path))
                continue;

            var entry = knowledge.Find(folder.Path);
            if (entry is { SafeToDelete: not DeleteHint.No })
            {
                known.Add(new(folder, entry));
                continue;
            }

            if (folder.Children.Any(c => c.Bytes >= minBytes))
            {
                foreach (var child in folder.Children)
                    pending.Push(child);
            }
            else if (entry is null)
            {
                unknown.Add(folder);
            }
        }

        return new ReportFolders(
            known.OrderByDescending(k => k.Folder.Bytes).ToList(),
            unknown.OrderByDescending(f => f.Bytes).Take(maxUnknown).ToList());
    }
}
