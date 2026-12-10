using System.Globalization;
using CacheSweep.Core.Platform;
using CacheSweep.Core.Rules;

namespace CacheSweep.Core.Tests;

public sealed class RuleLoaderTests
{
    [Fact]
    public void Built_in_rules_load_with_unique_ids()
    {
        var result = RuleLoader.Load(userDirectory: null);

        Assert.Empty(result.Warnings);
        Assert.NotEmpty(result.Rules);
        Assert.Equal(result.Rules.Count, result.Rules.Select(r => r.Id).Distinct().Count());
        Assert.All(result.Rules.Where(r => r.Safety is Safety.ReviewOnly or Safety.Info),
            r => Assert.Equal(CleanAction.None, r.Action));
    }

    [Fact]
    public void User_rules_override_by_id_and_add_new_ones()
    {
        using var box = new Sandbox();
        box.File_("x");
        File.WriteAllText(box.PathOf(RuleLoader.UserFileName),
            """[{"id":"npm-cache","name":"Mine","safety":"Safe"},{"id":"extra","name":"Extra"}]""");

        var result = RuleLoader.Load(box.Root);

        Assert.Equal("Mine", result.Rules.Single(r => r.Id == "npm-cache").Name.For("en"));
        Assert.Contains(result.Rules, r => r.Id == "extra");
    }

    [Fact]
    public void Broken_user_file_keeps_the_built_in_rules()
    {
        var result = RuleLoader.Merge(RuleLoader.ReadBuiltIn(), "{ not json");

        Assert.Single(result.Warnings);
        Assert.NotEmpty(result.Rules);
    }

    [Fact]
    public void Review_only_rules_never_keep_a_delete_action()
    {
        var result = RuleLoader.Merge("[]", """[{"id":"a","safety":"ReviewOnly","action":"Delete"}]""");

        Assert.Equal(CleanAction.None, result.Rules.Single().Action);
    }

    [Theory]
    [InlineData(0, "0,0 KB")]
    [InlineData(1_500, "1,5 KB")]
    [InlineData(999_999, "1,0 MB")]
    [InlineData(12_400_000_000, "12,4 GB")]
    public void Sizes_use_decimal_units(long bytes, string expected) =>
        Assert.Equal(expected, SizeFormatter.Format(bytes, CultureInfo.GetCultureInfo("id-ID")));
}
