using CacheSweep.Core.Cleaning;
using CacheSweep.Core.Platform;
using CacheSweep.Core.Projects;

namespace CacheSweep.Core.Tests;

public sealed class ProjectTests : IDisposable
{
    /// <summary>"Recycles" into a folder inside the sandbox; the real Recycle Bin is never used.</summary>
    private sealed class FakeRecycleBin(string bin) : IRecycleBin
    {
        public List<string> Moved { get; } = [];
        public bool HasBin { get; set; } = true;

        public RecycleBinStats? Query() => null;
        public bool Empty() => throw new InvalidOperationException();
        public bool Supports(string path) => HasBin;

        public bool Move(string path)
        {
            Directory.CreateDirectory(bin);
            Directory.Move(path, Path.Combine(bin, Moved.Count.ToString()));
            Moved.Add(path);
            return true;
        }
    }

    private const int Old = 90;

    private readonly Sandbox _box = new();
    private readonly FakeRecycleBin _bin;
    private readonly PhysicalFileSystem _files = new();

    public ProjectTests() => _bin = new FakeRecycleBin(_box.PathOf("bin-of-fake"));

    public void Dispose() => _box.Dispose();

    private Task<IReadOnlyList<BuildFolder>> Find(string root = "root", ProtectedFolders? folders = null) =>
        new ProjectFinder(_files, _bin, new PathGuard(folders ?? new ProtectedFolders()))
            .FindAsync([_box.PathOf(root)], 30);

    private Task<CleanReport> Recycle(params BuildFolder[] folders) =>
        new Cleaner(_files, new PathExpander(_files), _bin, new PathGuard(new ProtectedFolders()))
            .RecycleBuildFoldersAsync(folders, 30);

    private IEnumerable<string> Names(IEnumerable<BuildFolder> found) =>
        found.Select(f => Path.GetRelativePath(_box.PathOf("root"), f.Path)).Order(StringComparer.Ordinal);

    [Fact]
    public async Task Every_build_folder_of_the_table_is_found_next_to_its_marker()
    {
        (string Project, string Marker, string Folder)[] cases =
        [
            ("node", "package.json", "node_modules"), ("web", "package.json", "dist"),
            ("next", "package.json", ".next"), ("astro", "package.json", ".astro"),
            ("cs", "a.csproj", "bin"), ("vb", "a.vbproj", "obj"), ("fs", "a.fsproj", "obj"),
            ("flutter", "pubspec.yaml", ".dart_tool"), ("flutter2", "pubspec.yaml", "build"),
            ("gradle", "build.gradle.kts", "build"), ("gradle2", "settings.gradle", ".gradle"),
            ("py", "main.py", "__pycache__"), ("venv", "requirements.txt", ".venv"),
            ("venv2", "pyproject.toml", ".venv")
        ];
        foreach (var (project, marker, folder) in cases)
        {
            _box.File_($@"root\{project}\{marker}", ageDays: Old);
            _box.File_($@"root\{project}\{folder}\out.bin", 10);
        }

        var found = await Find();

        Assert.Equal(cases.Select(c => $@"{c.Project}\{c.Folder}").Order(StringComparer.Ordinal), Names(found));
        Assert.All(found, f => Assert.Equal((10, BuildFolderBlock.None), (f.Bytes, f.Block)));
    }

    [Fact]
    public async Task Folders_without_a_marker_beside_them_are_not_detected()
    {
        _box.File_(@"root\a\node_modules\pkg\package.json", ageDays: Old);
        _box.File_(@"root\a\node_modules\pkg\dist\x.js", ageDays: Old);
        _box.File_(@"root\b\bin\x.dll", ageDays: Old);
        _box.File_(@"root\b\package.json", ageDays: Old);
        _box.File_(@"root\c\sub\build\x", ageDays: Old);
        _box.File_(@"root\c\pubspec.yaml", ageDays: Old);

        Assert.Empty(await Find());
    }

    [Fact]
    public async Task Recently_modified_projects_are_skipped()
    {
        _box.File_(@"root\fresh\package.json", ageDays: Old);
        _box.File_(@"root\fresh\src\index.js");
        _box.File_(@"root\fresh\node_modules\x", ageDays: Old);

        // New build output does not make a project new.
        _box.File_(@"root\stale\package.json", ageDays: Old);
        _box.File_(@"root\stale\node_modules\x");

        // A subproject is as new as the project around it.
        _box.File_(@"root\app\pubspec.yaml");
        _box.File_(@"root\app\android\build.gradle", ageDays: Old);
        _box.File_(@"root\app\android\.gradle\x", ageDays: Old);

        Assert.Equal([@"stale\node_modules"], Names(await Find()));
    }

    [Fact]
    public async Task Git_folders_are_never_entered()
    {
        _box.File_(@"root\p\.git\hooks\package.json", ageDays: Old);
        _box.File_(@"root\p\.git\hooks\node_modules\x", ageDays: Old);
        _box.File_(@"root\p\.git\index");
        _box.File_(@"root\p\package.json", ageDays: Old);
        _box.File_(@"root\p\dist\x");

        Assert.Equal([@"p\dist"], Names(await Find()));
        Assert.Empty(await Find(@"root\p\.git\hooks"));
    }

    [Fact]
    public async Task A_build_folder_holding_a_git_folder_is_not_moved()
    {
        _box.File_(@"root\p\package.json", ageDays: Old);
        _box.File_(@"root\p\node_modules\dep\.git\config");

        var found = Assert.Single(await Find());
        var report = await Recycle(found);

        Assert.Equal(BuildFolderBlock.ContainsGit, found.Block);
        Assert.Equal(1, report.SkippedCount);
        Assert.Empty(_bin.Moved);
    }

    [Fact]
    public async Task Paths_too_long_for_the_Recycle_Bin_block_the_folder()
    {
        _box.File_(@"root\p\package.json", ageDays: Old);
        _box.File_($@"root\p\node_modules\{new string('a', 120)}\{new string('b', 120)}\x.js");

        var found = Assert.Single(await Find());
        var report = await Recycle(found);

        Assert.Equal(BuildFolderBlock.PathTooLong, found.Block);
        Assert.Equal(1, report.SkippedCount);
        Assert.Empty(_bin.Moved);
    }

    [Fact]
    public async Task Reparse_points_are_not_followed()
    {
        _box.File_(@"elsewhere\package.json", ageDays: Old);
        _box.File_(@"elsewhere\node_modules\x", 500);
        _box.Directory_("root");
        _box.Junction(@"root\link", _box.PathOf("elsewhere"));
        _box.File_(@"root\p\package.json", ageDays: Old);
        _box.File_(@"root\p\node_modules\x", 3);
        _box.Junction(@"root\p\node_modules\linked", _box.PathOf("elsewhere"));

        var found = Assert.Single(await Find());
        var report = await Recycle(found);

        Assert.Equal(3, found.Bytes);
        Assert.Equal(BuildFolderBlock.ContainsLink, found.Block);
        Assert.Equal(1, report.SkippedCount);
        Assert.Empty(_bin.Moved);
        Assert.Empty(await Find(@"root\link"));
        Assert.True(File.Exists(_box.PathOf(@"elsewhere\node_modules\x")));
    }

    [Fact]
    public async Task Folders_outside_the_root_are_refused()
    {
        _box.File_(@"other\package.json", ageDays: Old);
        _box.File_(@"other\node_modules\x");
        _box.Directory_("root");

        var report = await Recycle(new BuildFolder
        {
            Path = _box.PathOf(@"other\node_modules"),
            Root = _box.PathOf("root"),
            Project = _box.PathOf("other")
        });

        Assert.Equal(1, report.SkippedCount);
        Assert.Empty(_bin.Moved);
        Assert.True(File.Exists(_box.PathOf(@"other\node_modules\x")));
    }

    [Fact]
    public async Task Protected_locations_and_drives_without_a_bin_are_blocked()
    {
        _box.File_(@"root\p\package.json", ageDays: Old);
        _box.File_(@"root\p\dist\x");

        var guarded = await Find(folders: new ProtectedFolders { Subtrees = [_box.PathOf(@"root\p")] });
        _bin.HasBin = false;
        var removable = await Find();

        Assert.Equal(BuildFolderBlock.Protected, Assert.Single(guarded).Block);
        Assert.Equal(BuildFolderBlock.NoRecycleBin, Assert.Single(removable).Block);
    }

    [Fact]
    public async Task Moving_takes_the_whole_folder_and_is_logged()
    {
        _box.File_(@"root\p\package.json", ageDays: Old);
        _box.File_(@"root\p\node_modules\a\b.js", 7);

        var found = await Find();
        var report = await Recycle([.. found]);
        var log = File.ReadAllText(CleanLog.Write(report, _box.PathOf("logs"), DateTimeOffset.Now));

        Assert.Equal([_box.PathOf(@"root\p\node_modules")], _bin.Moved);
        Assert.Equal((1, 7, 0), (report.RemovedFiles, report.RemovedBytes, report.SkippedCount));
        Assert.True(File.Exists(_box.PathOf(@"root\p\package.json")));
        Assert.Contains(@"root\p\node_modules (RecycleBin): 1 files, 7 bytes", log);
    }

    [Fact]
    public async Task A_project_edited_after_the_search_is_left_alone()
    {
        _box.File_(@"root\p\package.json", ageDays: Old);
        _box.File_(@"root\p\dist\x");

        var found = await Find();
        _box.File_(@"root\p\new.js");
        var report = await Recycle([.. found]);

        Assert.Equal(1, report.SkippedCount);
        Assert.Empty(_bin.Moved);
    }

    /// <summary>The real file system, except that one folder cannot be listed.</summary>
    private sealed class UnreadableFolder(string unreadable) : IFileSystem
    {
        private readonly PhysicalFileSystem _inner = new();

        public FileSystemInfo? GetEntry(string path) => _inner.GetEntry(path);

        public IEnumerable<FileSystemInfo> Enumerate(string directory, string pattern = "*") =>
            IsUnreadable(directory) ? throw new UnauthorizedAccessException(directory) : _inner.Enumerate(directory, pattern);

        public IEnumerable<FileSystemInfo> EnumerateAll(string directory) =>
            IsUnreadable(directory) ? throw new UnauthorizedAccessException(directory) : _inner.EnumerateAll(directory);

        public void DeleteFile(string path) => throw new InvalidOperationException();
        public void DeleteEmptyDirectory(string path) => throw new InvalidOperationException();

        private bool IsUnreadable(string directory) =>
            Path.TrimEndingDirectorySeparator(directory).Equals(unreadable, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_project_with_an_unreadable_folder_is_never_treated_as_old()
    {
        _box.File_(@"root\app\package.json", ageDays: Old);
        _box.File_(@"root\app\node_modules\x.js", 10, ageDays: Old);
        _box.File_(@"root\app\src\recent.js", ageDays: Old);
        var files = new UnreadableFolder(_box.PathOf(@"root\app\src"));

        var found = await new ProjectFinder(files, _bin, new PathGuard(new ProtectedFolders()))
            .FindAsync([_box.PathOf("root")], 30);

        Assert.Empty(found);
    }

    [Fact]
    public async Task A_folder_that_became_unreadable_after_the_search_is_not_moved()
    {
        _box.File_(@"root\app\package.json", ageDays: Old);
        _box.File_(@"root\app\node_modules\x.js", 10, ageDays: Old);
        _box.File_(@"root\app\src\recent.js", ageDays: Old);
        var found = await Find();
        Assert.Single(found);

        var files = new UnreadableFolder(_box.PathOf(@"root\app\src"));
        var report = await new Cleaner(files, new PathExpander(files), _bin, new PathGuard(new ProtectedFolders()))
            .RecycleBuildFoldersAsync(found, 30);

        Assert.Empty(_bin.Moved);
        Assert.Equal(1, report.SkippedCount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task An_age_threshold_below_one_day_is_rejected(int days)
    {
        _box.File_(@"root\app\package.json");
        _box.File_(@"root\app\node_modules\x.js");

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            new ProjectFinder(_files, _bin, new PathGuard(new ProtectedFolders()))
                .FindAsync([_box.PathOf("root")], days));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            new Cleaner(_files, new PathExpander(_files), _bin, new PathGuard(new ProtectedFolders()))
                .RecycleBuildFoldersAsync([], days));
        Assert.Empty(_bin.Moved);
    }
}
