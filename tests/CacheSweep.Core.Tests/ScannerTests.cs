using CacheSweep.Core.Platform;
using CacheSweep.Core.Rules;
using CacheSweep.Core.Scanning;

namespace CacheSweep.Core.Tests;

public sealed class ScannerTests : IDisposable
{
    private sealed class FakeRecycleBin : IRecycleBin
    {
        public RecycleBinStats? Query() => new(500, 3);
        public bool Supports(string path) => true;
        public bool Empty() => throw new InvalidOperationException("Scanning must not empty.");
        public bool Move(string path) => throw new InvalidOperationException("Scanning must not move.");
    }

    private readonly Sandbox _box = new();
    private readonly Scanner _scanner;

    public ScannerTests()
    {
        var fileSystem = new PhysicalFileSystem();
        var expander = new PathExpander(fileSystem, name => name == "BOX" ? _box.Root : null);
        _scanner = new Scanner(fileSystem, expander, new FakeRecycleBin());
    }

    public void Dispose() => _box.Dispose();

    private async Task<RuleScanResult> Scan(CleanupRule rule) => (await _scanner.ScanAsync([rule])).Single();

    private static CleanupRule Rule(params string[] paths) => new() { Id = "test", Paths = paths };

    [Fact]
    public async Task Sums_files_in_subfolders_including_hidden_ones()
    {
        _box.File_(@"cache\a.bin", 100);
        var hidden = _box.File_(@"cache\sub\b.bin", 50);
        File.SetAttributes(hidden, FileAttributes.Hidden);

        var result = await Scan(Rule(@"%BOX%\cache"));

        Assert.Equal(150, result.TotalBytes);
        Assert.Equal(2, result.FileCount);
        Assert.Equal(100, result.LargestFiles[0].Bytes);
    }

    [Fact]
    public async Task MinAgeDays_counts_only_older_files()
    {
        _box.File_(@"temp\old.tmp", 10, ageDays: 3);
        _box.File_(@"temp\new.tmp", 20);

        var result = await Scan(Rule(@"%BOX%\temp") with { MinAgeDays = 1 });

        Assert.Equal(10, result.TotalBytes);
        Assert.Equal(1, result.FileCount);
    }

    [Fact]
    public async Task Pattern_filters_file_names()
    {
        _box.File_(@"logs\sub\a.log", 10);
        _box.File_(@"logs\sub\a.txt", 20);

        var result = await Scan(Rule(@"%BOX%\logs") with { Pattern = "*.log" });

        Assert.Equal(10, result.TotalBytes);
    }

    [Fact]
    public async Task Does_not_follow_reparse_points()
    {
        _box.File_(@"precious\keep.bin", 1000);
        _box.File_(@"cache\a.bin", 5);
        _box.Junction(@"cache\link", _box.PathOf("precious"));

        var result = await Scan(Rule(@"%BOX%\cache"));
        var viaLink = await Scan(Rule(@"%BOX%\cache\link"));

        Assert.Equal(5, result.TotalBytes);
        Assert.False(viaLink.Found);
    }

    [Fact]
    public async Task KeepNewest_leaves_the_latest_version_out()
    {
        _box.File_(@"dists\gradle-8.2-bin\a", 1);
        _box.File_(@"dists\gradle-8.10-bin\a", 2);
        _box.File_(@"dists\gradle-8.10-all\a", 4);
        _box.File_(@"dists\unversioned\a", 8);

        var result = await Scan(Rule(@"%BOX%\dists\*") with { KeepNewest = 1 });

        Assert.Equal([_box.PathOf(@"dists\gradle-8.2-bin")], result.Paths);
        Assert.Equal(1, result.TotalBytes);
    }

    [Fact]
    public async Task Recycle_bin_size_comes_from_the_platform()
    {
        var result = await Scan(new CleanupRule { Id = "bin", Action = CleanAction.EmptyRecycleBin });

        Assert.Equal(500, result.TotalBytes);
        Assert.Equal(3, result.FileCount);
    }

    [Fact]
    public async Task Cancellation_stops_the_scan()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _scanner.ScanAsync([Rule(@"%BOX%")], cancellationToken: source.Token));
    }

    [Fact]
    public async Task Scanning_changes_nothing()
    {
        var file = _box.File_(@"cache\a.bin", 7, ageDays: 5);
        var written = File.GetLastWriteTimeUtc(file);

        await Scan(Rule(@"%BOX%\cache"));

        Assert.True(File.Exists(file));
        Assert.Equal(written, File.GetLastWriteTimeUtc(file));
    }
}
