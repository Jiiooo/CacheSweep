using System.Globalization;
using CacheSweep.Core.Platform;
using CacheSweep.Core.Rules;

namespace CacheSweep.Core.Tests;

public sealed class LocalizationTests
{
    [Fact]
    public void Every_built_in_rule_has_both_languages()
    {
        using var json = System.Text.Json.JsonDocument.Parse(RuleLoader.ReadBuiltIn());

        Assert.All(json.RootElement.EnumerateArray(), rule =>
            Assert.All(new[] { "category", "name", "description", "consequence" }, field =>
            {
                var text = rule.GetProperty(field);
                Assert.NotEmpty(text.GetProperty("en").GetString()!);
                Assert.NotEmpty(text.GetProperty("id").GetString()!);
            }));
    }

    [Fact]
    public void Rule_texts_follow_the_language()
    {
        var rule = RuleLoader.Load(userDirectory: null).Rules.Single(r => r.Id == "user-temp");

        Assert.Equal("User temporary files", rule.Name.For("en"));
        Assert.Equal("File sementara pengguna", rule.Name.For("id"));
        Assert.Equal("Sistem", rule.Category.For("id"));
    }

    [Fact]
    public void A_missing_language_falls_back_to_the_other_one()
    {
        var rules = RuleLoader.Merge("[]",
            """[{"id":"a","name":{"en":"Only English"},"description":{"ID":"Hanya Indonesia"},"consequence":null}]""");
        var rule = rules.Rules.Single();

        Assert.Equal("Only English", rule.Name.For("id"));
        Assert.Equal("Hanya Indonesia", rule.Description.For("id"));
        Assert.Equal("Hanya Indonesia", rule.Description.For("en"));
        Assert.Equal("", rule.Consequence.For("en"));
        Assert.Equal("", rule.Category.For("en"));
    }

    [Fact]
    public void An_old_user_file_with_plain_strings_still_loads()
    {
        using var box = new Sandbox();
        File.WriteAllText(box.PathOf(RuleLoader.UserFileName), """
            [{ "id": "npm-cache", "category": "Developer", "name": "npm punyaku",
               "paths": ["%LOCALAPPDATA%\\npm-cache"], "safety": "Caution", "action": "Delete",
               "description": "Deskripsi lama.", "consequence": "Akibat lama." }]
            """);

        var result = RuleLoader.Load(box.Root);
        var rule = result.Rules.Single(r => r.Id == "npm-cache");

        Assert.Empty(result.Warnings);
        Assert.All(new[] { "en", "id" }, language =>
        {
            Assert.Equal("npm punyaku", rule.Name.For(language));
            Assert.Equal("Deskripsi lama.", rule.Description.For(language));
            Assert.Equal("Akibat lama.", rule.Consequence.For(language));
        });
        Assert.Equal(CleanAction.Delete, rule.Action);
    }

    [Theory]
    [InlineData("id", "12,4 GB", "1,5 KB")]
    [InlineData("en", "12.4 GB", "1.5 KB")]
    public void Sizes_follow_the_language(string language, string large, string small)
    {
        var culture = AppLanguage.CultureOf(language);

        Assert.Equal(large, SizeFormatter.Format(12_400_000_000, culture));
        Assert.Equal(small, SizeFormatter.Format(1_500, culture));
    }

    [Theory]
    [InlineData(null, "id-ID", "id")]
    [InlineData(null, "en-GB", "en")]
    [InlineData(null, "ja-JP", "en")]
    [InlineData("en", "id-ID", "en")]
    [InlineData("id", "en-US", "id")]
    [InlineData("fr", "id-ID", "id")]
    public void Starting_language_prefers_the_saved_choice_then_Windows(string? saved, string windows, string expected) =>
        Assert.Equal(expected, AppLanguage.Resolve(saved, CultureInfo.GetCultureInfo(windows)));

    [Fact]
    public void Settings_round_trip_and_survive_a_broken_file()
    {
        using var box = new Sandbox();
        var path = box.PathOf(@"CacheSweep\settings.json");

        Assert.Null(AppSettings.Load(path).Language);

        new AppSettings { Language = "id" }.Save(path);
        Assert.Equal("id", AppSettings.Load(path).Language);

        File.WriteAllText(path, "{ not json");
        Assert.Null(AppSettings.Load(path).Language);
    }
}
