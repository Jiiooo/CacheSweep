namespace CacheSweep.Core.Platform;

/// <summary>Thin view of the file system, so scanning and cleaning can be tested in a sandbox.</summary>
public interface IFileSystem
{
    /// <summary>The file or folder at <paramref name="path"/>, or null if it does not exist.</summary>
    FileSystemInfo? GetEntry(string path);

    /// <summary>Direct children of a folder. Reparse points and inaccessible entries are left out.</summary>
    IEnumerable<FileSystemInfo> Enumerate(string directory, string pattern = "*");

    /// <summary>
    /// Direct children including reparse points. Throws when the folder cannot be read, so a caller
    /// never mistakes a partial listing for the whole content.
    /// </summary>
    IEnumerable<FileSystemInfo> EnumerateAll(string directory);

    /// <summary>Permanently deletes one file. Read-only and locked files throw.</summary>
    void DeleteFile(string path);

    /// <summary>Removes a folder only if it is empty; throws otherwise.</summary>
    void DeleteEmptyDirectory(string path);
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

    private static readonly EnumerationOptions Everything = new()
    {
        IgnoreInaccessible = false,
        AttributesToSkip = 0,
        RecurseSubdirectories = false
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

    public IEnumerable<FileSystemInfo> EnumerateAll(string directory) =>
        new DirectoryInfo(directory).EnumerateFileSystemInfos("*", Everything);

    public void DeleteFile(string path) => File.Delete(path);

    public void DeleteEmptyDirectory(string path) => Directory.Delete(path, recursive: false);
}
