using CacheSweep.Core.Cleaning;
using CacheSweep.Core.Exploring;
using CacheSweep.Core.Knowledge;
using CacheSweep.Core.Platform;
using CacheSweep.Core.Reporting;

namespace CacheSweep.Core.Tests;

public sealed class ReportTests : IDisposable
{
    private readonly Sandbox _sandbox = new();

    public void Dispose() => _sandbox.Dispose();

    [Fact]
    public async Task Large_folders_are_split_into_known_and_unknown_without_those_the_rules_cover()
    {
        void Add(string relative, int bytes) => _sandbox.File_(Path.Combine("home", relative, "f.bin"), bytes);
        Add(@"app\cache", 5000);      // covered by a rule
        Add(@"app\data\deep", 3000);  // unknown: named instead of its parents
        Add(@"sdk\images", 4000);     // known, so not entered
        Add(@"system\big", 2000);     // inside a folder not to delete: still looked into
        Add("tiny", 10);
        Add("other", 1500);

        var files = new PhysicalFileSystem();
        var root = await new FolderExplorer(files).ExploreAsync(_sandbox.PathOf("home"));
        var knowledge = KnowledgeBase.Index(
        [
            new KnownFolder { Paths = [_sandbox.PathOf(@"home\sdk")], SafeToDelete = DeleteHint.Careful },
            new KnownFolder { Paths = [_sandbox.PathOf(@"home\system")], SafeToDelete = DeleteHint.No }
        ], new PathExpander(files));

        var report = ReportFolders.Pick(root, knowledge, [_sandbox.PathOf(@"home\app\cache") + @"\"], minBytes: 1000);

        Assert.Equal([_sandbox.PathOf(@"home\sdk")], report.Known.Select(k => k.Folder.Path));
        Assert.Equal(["deep", "big", "other"], report.Unknown.Select(f => f.Name));
        Assert.Equal(["deep"], ReportFolders.Pick(root, knowledge, [_sandbox.PathOf(@"home\app\cache")], 1000, 1)
            .Unknown.Select(f => f.Name));
    }
}

/// <summary>The remover works on a sandbox profile and a fake Recycle Bin.</summary>
public sealed class FolderRemoverTests : IDisposable
{
    private sealed class FakeRecycleBin : IRecycleBin
    {
        public List<string> Moved { get; } = [];
        public bool HasBin { get; set; } = true;
        public RecycleBinStats? Query() => null;
        public bool Empty() => throw new InvalidOperationException();
        public bool Supports(string path) => HasBin;

        public bool Move(string path)
        {
            Moved.Add(path);
            return true;
        }
    }

    private readonly Sandbox _sandbox = new();
    private readonly FakeRecycleBin _bin = new();

    public void Dispose() => _sandbox.Dispose();

    private FolderRemover Remover() => new(new PhysicalFileSystem(), _bin,
        new PathGuard(new ProtectedFolders
        {
            UserProfile = _sandbox.PathOf("home"),
            Subtrees = [_sandbox.PathOf(@"home\Videos")]
        }),
        _sandbox.PathOf("home"));

    private string Folder(string relative)
    {
        _sandbox.File_(Path.Combine(relative, "f.bin"), 7);
        return _sandbox.PathOf(relative);
    }

    [Fact]
    public void An_ordinary_folder_in_the_profile_is_moved()
    {
        var path = Folder(@"home\.tool\cache");

        Assert.Equal(new FolderCheck(FolderBlock.None, 7, 1), Remover().Check(path));
        Assert.True(Remover().Move(path));
        Assert.Equal([path], _bin.Moved);
    }

    [Theory]
    [InlineData("home", FolderBlock.Protected)]
    [InlineData(@"outside\x", FolderBlock.Protected)]
    [InlineData(@"home\Videos\Zoom", FolderBlock.Protected)]
    [InlineData(@"home\AppData", FolderBlock.Sensitive)]
    [InlineData(@"home\AppData\Local\Google", FolderBlock.Sensitive)]
    [InlineData(@"home\AppData\Local\Microsoft\Edge\User Data\Default", FolderBlock.Sensitive)]
    [InlineData(@"home\.ssh", FolderBlock.Sensitive)]
    [InlineData(@"home\repo\.git\objects", FolderBlock.Protected)]
    public void Protected_and_sensitive_folders_are_never_moved(string relative, FolderBlock expected)
    {
        var path = Folder(relative);

        Assert.Equal(expected, Remover().Check(path).Block);
        Assert.False(Remover().Move(path));
        Assert.Empty(_bin.Moved);
    }

    [Fact]
    public void A_folder_with_a_repository_or_without_a_recycle_bin_stays()
    {
        Folder(@"home\code\.git");
        Assert.Equal(FolderBlock.ContainsGit, Remover().Check(_sandbox.PathOf(@"home\code")).Block);

        _bin.HasBin = false;
        Assert.False(Remover().Move(Folder(@"home\other")));
        Assert.Empty(_bin.Moved);
    }
}
