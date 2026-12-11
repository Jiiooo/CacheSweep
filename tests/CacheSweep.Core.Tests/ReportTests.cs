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
