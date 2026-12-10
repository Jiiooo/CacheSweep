using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace CacheSweep.Core.Tests;

/// <summary>The App is WPF, so its resource files are checked as XML instead of through a reference.</summary>
public sealed class ResourceTests
{
    private static Dictionary<string, string> Load(string fileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(directory.FullName, "CacheSweep.sln")))
            directory = directory.Parent ?? throw new InvalidOperationException("Repository root not found.");

        var path = Path.Combine(directory.FullName, "src", "CacheSweep.App", "Localization", fileName);
        return XDocument.Load(path).Root!.Elements("data")
            .ToDictionary(e => e.Attribute("name")!.Value, e => e.Element("value")!.Value);
    }

    private static IEnumerable<string> Placeholders(string text) =>
        Regex.Matches(text, @"\{\d+[^}]*\}").Select(m => m.Value).Order();

    [Fact]
    public void Both_languages_have_the_same_keys_and_placeholders()
    {
        var indonesian = Load("Strings.resx");
        var english = Load("Strings.en.resx");

        Assert.Equal(indonesian.Keys.Order(), english.Keys.Order());
        Assert.All(indonesian, pair =>
        {
            Assert.NotEmpty(english[pair.Key]);
            Assert.Equal(Placeholders(pair.Value), Placeholders(english[pair.Key]));
        });
    }
}
