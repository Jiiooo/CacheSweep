namespace CacheSweep.Core.Platform;

/// <summary>Thin read-only view of the file system, so scanning can be tested in a sandbox.</summary>
public interface IFileSystem
{
    /// <summary>The file or folder at <paramref name="path"/>, or null if it does not exist.</summary>
    FileSystemInfo? GetEntry(string path);

    /// <summary>Direct children of a folder. Reparse points and inaccessible entries are left out.</summary>
    IEnumerable<FileSystemInfo> Enumerate(string directory, string pattern = "*");
}

public sealed class PhysicalFileSystem : IFileSystem
{
    private static readonly EnumerationOptions Options = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        RecurseSubdirectories = false,
        MatchType = MatchType.Simple
    };

    public FileSystemInfo? GetEntry(string path)
    {
        var directory = new DirectoryInfo(path);
        if (directory.Exists)
            return directory;

        var file = new FileInfo(path);
        return file.Exists ? file : null;
    }

    public IEnumerable<FileSystemInfo> Enumerate(string directory, string pattern = "*") =>
        new DirectoryInfo(directory).EnumerateFileSystemInfos(pattern, Options);
}
