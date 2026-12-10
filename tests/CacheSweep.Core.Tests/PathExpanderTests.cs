using CacheSweep.Core.Platform;

namespace CacheSweep.Core.Tests;

public sealed class PathExpanderTests : IDisposable
{
    private readonly Sandbox _box = new();
    private readonly PathExpander _expander;

    public PathExpanderTests() =>
        _expander = new PathExpander(new PhysicalFileSystem(), name => name == "BOX" ? _box.Root : null);

    public void Dispose() => _box.Dispose();

    [Fact]
    public void Expands_environment_variables()
    {
        var cache = _box.Directory_(@"npm-cache");

        Assert.Equal([cache], _expander.Expand(@"%BOX%\npm-cache"));
    }

    [Fact]
    public void Missing_paths_and_unknown_variables_yield_nothing()
    {
        Assert.Empty(_expander.Expand(@"%BOX%\nope"));
        Assert.Empty(_expander.Expand(@"%UNKNOWN%\nope"));
        Assert.Empty(_expander.Expand(@"relative\path"));
    }

    [Fact]
    public void Wildcard_matches_one_folder_level_only()
    {
        var first = _box.Directory_(@"User Data\Default\Cache");
        var second = _box.Directory_(@"User Data\Profile 1\Cache");
        _box.Directory_(@"User Data\Deep\Nested\Cache");
        _box.File_(@"User Data\Local State");

        var result = _expander.Expand(@"%BOX%\User Data\*\Cache");

        Assert.Equal([first, second], result.Order());
    }

    [Fact]
    public void Wildcard_in_the_last_segment_can_match_files()
    {
        var thumbs = _box.File_(@"Explorer\thumbcache_32.db");
        _box.File_(@"Explorer\iconcache_32.db");

        Assert.Equal([thumbs], _expander.Expand(@"%BOX%\Explorer\thumbcache_*.db"));
    }

    [Fact]
    public void Rejects_paths_that_climb_out()
    {
        _box.Directory_("a");

        Assert.Empty(_expander.Expand(@"%BOX%\a\..\a"));
    }

    [Fact]
    public void Skips_reparse_points()
    {
        var outside = _box.Directory_(@"outside\Cache");
        _box.Directory_("profiles");
        _box.Junction(@"profiles\linked", _box.PathOf("outside"));

        Assert.True(Directory.Exists(outside));
        Assert.Empty(_expander.Expand(@"%BOX%\profiles\*\Cache"));
        Assert.Empty(_expander.Expand(@"%BOX%\profiles\linked\Cache"));
    }
}
