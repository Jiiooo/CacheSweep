using CacheSweep.Core.Platform;

namespace CacheSweep.Core.Exploring;

public sealed record ExploreProgress(long Folders, long Bytes, string CurrentPath);

/// <summary>
/// Measures a drive or folder and everything below it. Strictly read-only. Junctions, symlinks and
/// other reparse points are neither followed nor counted.
/// </summary>
public sealed class FolderExplorer(IFileSystem fileSystem)
{
    private const int ProgressIntervalMs = 150;

    /// <summary>The whole tree is kept, so drilling down needs no second scan.</summary>
    /// <exception cref="DirectoryNotFoundException">The folder does not exist or is itself a link.</exception>
    public Task<FolderNode> ExploreAsync(
        string path,
        IProgress<ExploreProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => Explore(Path.GetFullPath(path), progress, cancellationToken), cancellationToken);

    private FolderNode Explore(string path, IProgress<ExploreProgress>? progress, CancellationToken cancellationToken)
    {
        if (fileSystem.GetEntry(path) is not DirectoryInfo directory || IsLink(directory))
            throw new DirectoryNotFoundException(path);

        var root = new FolderNode(path, parent: null);
        var nodes = new List<FolderNode> { root };
        var lastReport = Environment.TickCount64;
        long bytes = 0;

        // The list doubles as the queue: parents always come before their children.
        for (var i = 0; i < nodes.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var node = nodes[i];

            try
            {
                foreach (var entry in fileSystem.EnumerateAll(node.Path))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (IsLink(entry))
                        continue;

                    if (entry is DirectoryInfo)
                    {
                        var child = new FolderNode(entry.FullName, node);
                        node.Add(child);
                        nodes.Add(child);
                    }
                    else if (entry is FileInfo file)
                    {
                        node.OwnBytes += file.Length;
                        node.FileCount++;
                        bytes += file.Length;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                node.SkippedCount++;
            }

            if (progress is not null && Environment.TickCount64 - lastReport >= ProgressIntervalMs)
            {
                lastReport = Environment.TickCount64;
                progress.Report(new ExploreProgress(i + 1, bytes, node.Path));
            }
        }

        // Walking backwards visits every child before its parent.
        for (var i = nodes.Count - 1; i >= 0; i--)
        {
            var node = nodes[i];
            node.Bytes += node.OwnBytes;
            node.SortChildren();

            if (node.Parent is { } parent)
            {
                parent.Bytes += node.Bytes;
                parent.FileCount += node.FileCount;
                parent.SkippedCount += node.SkippedCount;
            }
        }

        return root;
    }

    private static bool IsLink(FileSystemInfo entry) =>
        (int)entry.Attributes != -1 && entry.Attributes.HasFlag(FileAttributes.ReparsePoint);
}
