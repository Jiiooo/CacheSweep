using CacheSweep.Core.Exploring;
using CacheSweep.Core.Knowledge;
using CacheSweep.Core.Platform;
using CacheSweep.Core.Rules;

namespace CacheSweep.Core.Tests;

public sealed class ExplorerTests
{
    private static readonly FolderExplorer Explorer = new(new PhysicalFileSystem());

    [Fact]
    public async Task Sizes_add_up_and_the_largest_folder_comes_first()
    {
        using var box = new Sandbox();
        box.File_(@"small\a", 10);
        box.File_(@"big\deep\deeper\b", 500);
        box.File_(@"big\c", 100);
        box.File_("own", 7);
        box.Directory_("empty");

        var root = await Explorer.ExploreAsync(box.Root);

        Assert.Equal(617, root.Bytes);
        Assert.Equal(7, root.OwnBytes);
        Assert.Equal(4, root.FileCount);
        Assert.Equal(["big", "small", "empty"], root.Children.Select(c => c.Name));
        Assert.Equal(600, root.Children[0].Bytes);
        Assert.Equal(500, root.Children[0].Children.Single().Bytes);
        Assert.Same(root, root.Children[0].Parent);
    }

    [Fact]
    public async Task Reparse_points_are_neither_listed_nor_counted()
    {
        using var box = new Sandbox();
        box.File_(@"outside\huge", 1000);
        box.File_(@"target\a", 1);
        box.Junction(@"target\link", box.PathOf("outside"));

        var root = await Explorer.ExploreAsync(box.PathOf("target"));

        Assert.Equal(1, root.Bytes);
        Assert.Empty(root.Children);
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => Explorer.ExploreAsync(box.PathOf(@"target\link")));
    }

    [Fact]
    public async Task A_cancelled_scan_stops()
    {
        using var box = new Sandbox();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Explorer.ExploreAsync(box.Root, cancellationToken: new CancellationToken(canceled: true)));
    }

    [Fact]
    public void Knowledge_matches_expanded_wildcard_paths_only()
    {
        using var box = new Sandbox();
        box.Directory_(@"tool\v1\Cache");
        var expander = new PathExpander(new PhysicalFileSystem(), name => name == "BASE" ? box.Root : null);
        var entry = new KnownFolder { Paths = [@"%BASE%\tool\*\Cache", @"%NOPE%\x"], Owner = "Tool" };

        var index = KnowledgeBase.Index([entry, entry with { Owner = "Later" }], expander);

        Assert.Equal("Tool", index.Find(box.PathOf(@"TOOL\v1\cache") + @"\")?.Owner);
        Assert.Null(index.Find(box.PathOf(@"tool\v1")));
    }

    [Fact]
    public void Built_in_knowledge_is_complete_in_both_languages()
    {
        var entries = KnowledgeBase.LoadBuiltIn();

        Assert.NotEmpty(entries);
        Assert.All(entries, e =>
        {
            Assert.NotEmpty(e.Paths);
            Assert.NotEmpty(e.Owner);
            Assert.All(e.Paths, p => Assert.StartsWith("%", p));
            Assert.NotEmpty(e.Description.For("en"));
            Assert.NotEqual(e.Description.For("en"), e.Description.For("id"));
        });
    }

    [Theory]
    [InlineData("vs-cache", Safety.Safe)]
    [InlineData("vs-packages", Safety.ReviewOnly)]
    [InlineData("steam-web-cache", Safety.Safe)]
    [InlineData("steam-shader-cache", Safety.Caution)]
    [InlineData("steam-downloads", Safety.Caution)]
    public void New_rules_load(string id, Safety safety)
    {
        var rule = RuleLoader.Load(userDirectory: null).Rules.Single(r => r.Id == id);

        Assert.Equal(safety, rule.Safety);
        Assert.NotEmpty(rule.Paths);
        Assert.NotEqual(rule.Description.For("en"), rule.Description.For("id"));
        Assert.NotEmpty(rule.Consequence.For("id"));
    }
}
