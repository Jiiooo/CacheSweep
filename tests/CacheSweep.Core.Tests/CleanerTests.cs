using CacheSweep.Core.Cleaning;
using CacheSweep.Core.Platform;
using CacheSweep.Core.Rules;

namespace CacheSweep.Core.Tests;

public sealed class CleanerTests : IDisposable
{
    /// <summary>Records calls instead of touching the real Recycle Bin.</summary>
    private sealed class FakeRecycleBin : IRecycleBin
    {
        public int EmptyCalls;
        public List<string> Moved { get; } = [];

        public RecycleBinStats? Query() => new(500, 3);

        public bool Empty()
        {
            EmptyCalls++;
            return true;
        }

        public bool Supports(string path) => true;

        public bool Move(string path)
        {
            Moved.Add(path);
            File.Delete(path);
            return true;
        }
    }

    private readonly Sandbox _box = new();
    private readonly FakeRecycleBin _bin = new();

    public void Dispose() => _box.Dispose();

    private Cleaner CreateCleaner(ProtectedFolders? folders = null)
    {
        var fileSystem = new PhysicalFileSystem();
        var expander = new PathExpander(fileSystem, name => name == "BOX" ? _box.Root : null);
        return new Cleaner(fileSystem, expander, _bin, new PathGuard(folders ?? new ProtectedFolders()));
    }

    private static CleanupRule Rule(params string[] paths) =>
        new() { Id = "test", Paths = paths, Safety = Safety.Safe, Action = CleanAction.Delete };

    private Task<CleanReport> Clean(CleanupRule rule, ProtectedFolders? folders = null) =>
        CreateCleaner(folders).CleanAsync([rule]);

    private bool Exists(string relative) => Path.Exists(_box.PathOf(relative));

    [Fact]
    public async Task Removes_only_the_content_of_the_target()
    {
        _box.File_(@"cache\a.bin", 10);
        _box.File_(@"cache\sub\deeper\b.bin", 20);
        _box.Directory_(@"cache\empty");
        _box.File_(@"outside.bin", 5);
        _box.File_(@"cache2\c.bin", 5);

        var report = await Clean(Rule(@"%BOX%\cache"));

        Assert.True(Exists("cache"));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_box.PathOf("cache")));
        Assert.True(Exists("outside.bin"));
        Assert.True(Exists(@"cache2\c.bin"));
        Assert.Equal(2, report.RemovedFiles);
        Assert.Equal(30, report.RemovedBytes);
        Assert.Equal(0, report.SkippedCount);
    }

    [Fact]
    public async Task Locked_and_read_only_files_are_skipped_and_counted()
    {
        _box.File_(@"cache\free.bin", 3);
        var locked = _box.File_(@"cache\sub\locked.bin", 4);
        var readOnly = _box.File_(@"cache\readonly.bin", 5);
        File.SetAttributes(readOnly, FileAttributes.ReadOnly);

        try
        {
            using var handle = new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None);
            var report = await Clean(Rule(@"%BOX%\cache"));

            Assert.Equal(1, report.RemovedFiles);
            Assert.Equal(3, report.RemovedBytes);
            Assert.Equal(2, report.SkippedCount);
            Assert.True(File.Exists(locked));
            Assert.True(File.Exists(readOnly));
        }
        finally
        {
            File.SetAttributes(readOnly, FileAttributes.Normal);
        }
    }

    [Fact]
    public async Task Reparse_points_are_not_followed()
    {
        _box.File_(@"precious\keep.bin", 100);
        _box.File_(@"cache\sub\a.bin", 1);
        _box.Junction(@"cache\sub\link", _box.PathOf("precious"));

        var report = await Clean(Rule(@"%BOX%\cache"));
        var viaLink = await Clean(Rule(@"%BOX%\cache\sub\link"));

        Assert.True(Exists(@"precious\keep.bin"));
        Assert.True(Exists(@"cache\sub\link"));
        Assert.Equal(1, report.RemovedFiles);
        Assert.Equal(0, viaLink.RemovedFiles);
    }

    [Fact]
    public async Task A_target_holding_a_protected_folder_is_refused()
    {
        _box.File_(@"cache\a.bin");
        _box.File_(@"cache\Documents\report.docx");

        var report = await Clean(
            Rule(@"%BOX%\cache"),
            new ProtectedFolders { Subtrees = [_box.PathOf(@"cache\Documents")] });

        Assert.Equal(0, report.RemovedFiles);
        Assert.Equal(1, report.SkippedCount);
        Assert.True(Exists(@"cache\a.bin"));
        Assert.True(Exists(@"cache\Documents\report.docx"));
    }

    [Fact]
    public async Task Git_folders_inside_a_target_are_left_alone()
    {
        _box.File_(@"cache\repo\.git\config");
        _box.File_(@"cache\repo\a.bin");

        var report = await Clean(Rule(@"%BOX%\cache"));

        Assert.True(Exists(@"cache\repo\.git\config"));
        Assert.False(Exists(@"cache\repo\a.bin"));
        Assert.Equal(1, report.SkippedCount);
    }

    [Fact]
    public async Task A_protected_target_is_not_emptied()
    {
        _box.File_(@"profile\a.bin");

        var report = await Clean(
            Rule(@"%BOX%\profile"),
            new ProtectedFolders { UserProfile = _box.PathOf("profile") });

        Assert.True(Exists(@"profile\a.bin"));
        Assert.Equal(1, report.SkippedCount);
    }

    [Theory]
    [InlineData(Safety.ReviewOnly, CleanAction.Delete)]
    [InlineData(Safety.Info, CleanAction.Delete)]
    [InlineData(Safety.ReviewOnly, CleanAction.RecycleBin)]
    [InlineData(Safety.Info, CleanAction.EmptyRecycleBin)]
    [InlineData(Safety.Safe, CleanAction.None)]
    public async Task Review_only_and_info_rules_never_remove_anything(Safety safety, CleanAction action)
    {
        _box.File_(@"cache\a.bin");

        var report = await Clean(Rule(@"%BOX%\cache") with { Safety = safety, Action = action });

        Assert.Empty(report.Rules);
        Assert.True(Exists(@"cache\a.bin"));
        Assert.Equal(0, _bin.EmptyCalls);
        Assert.Empty(_bin.Moved);
    }

    [Fact]
    public async Task MinAgeDays_keeps_new_files_and_new_empty_folders()
    {
        _box.File_(@"temp\old\old.tmp", 10, ageDays: 3);
        _box.File_(@"temp\new.tmp", 20);
        _box.Directory_(@"temp\just-created");

        var report = await Clean(Rule(@"%BOX%\temp") with { MinAgeDays = 1 });

        Assert.False(Exists(@"temp\old"));
        Assert.True(Exists(@"temp\new.tmp"));
        Assert.True(Exists(@"temp\just-created"));
        Assert.Equal(10, report.RemovedBytes);
    }

    [Fact]
    public async Task Pattern_and_file_targets_remove_only_matches()
    {
        _box.File_(@"x\thumbcache_1.db");
        _box.File_(@"x\other.db");
        _box.File_(@"logs\a.log");
        _box.File_(@"logs\a.txt");

        await Clean(Rule(@"%BOX%\x\thumbcache_*.db"));
        await Clean(Rule(@"%BOX%\logs") with { Pattern = "*.log" });

        Assert.False(Exists(@"x\thumbcache_1.db"));
        Assert.True(Exists(@"x\other.db"));
        Assert.False(Exists(@"logs\a.log"));
        Assert.True(Exists(@"logs\a.txt"));
    }

    [Fact]
    public async Task KeepNewest_spares_the_latest_version()
    {
        _box.File_(@"dists\gradle-8.2-bin\a");
        _box.File_(@"dists\gradle-8.10-bin\a");

        await Clean(Rule(@"%BOX%\dists\*") with { KeepNewest = 1 });

        Assert.False(Exists(@"dists\gradle-8.2-bin\a"));
        Assert.True(Exists(@"dists\gradle-8.10-bin\a"));
    }

    [Fact]
    public async Task Recycle_bin_actions_go_through_the_platform()
    {
        var file = _box.File_(@"cache\a.bin", 8);

        var report = await CreateCleaner().CleanAsync(
        [
            Rule(@"%BOX%\cache") with { Action = CleanAction.RecycleBin },
            new CleanupRule { Id = "bin", Safety = Safety.Caution, Action = CleanAction.EmptyRecycleBin }
        ]);

        // Emptying runs first so the files moved by this run stay recoverable.
        Assert.Equal("bin", report.Rules[0].Rule.Id);
        Assert.Equal(1, _bin.EmptyCalls);
        Assert.Equal([file], _bin.Moved);
        Assert.Equal(508, report.RemovedBytes);
    }

    [Fact]
    public async Task Cancellation_returns_a_report_without_removing_more()
    {
        _box.File_(@"cache\a.bin");
        using var source = new CancellationTokenSource();
        source.Cancel();

        var report = await CreateCleaner().CleanAsync([Rule(@"%BOX%\cache")], cancellationToken: source.Token);

        Assert.True(report.Cancelled);
        Assert.True(Exists(@"cache\a.bin"));
    }

    [Fact]
    public async Task Log_records_totals_and_skipped_files()
    {
        var locked = _box.File_(@"cache\locked.bin");
        _box.File_(@"cache\a.bin", 9);
        CleanReport report;
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
            report = await Clean(Rule(@"%BOX%\cache"));

        var log = File.ReadAllText(CleanLog.Write(report, _box.PathOf("logs"), DateTimeOffset.Now));

        Assert.Contains("test (Delete): 1 files, 9 bytes, 1 skipped", log);
        Assert.Contains("locked.bin", log);
    }
}
