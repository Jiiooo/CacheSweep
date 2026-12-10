using System.Text.Json;
using System.Text.Json.Serialization;

namespace CacheSweep.Core.Rules;

public enum RuleWarningKind
{
    /// <summary>rules.user.json could not be read or parsed.</summary>
    UserFileIgnored,

    /// <summary>A rule in rules.user.json has no id.</summary>
    MissingId
}

/// <summary>Worded by the UI in the user's language; <paramref name="Detail"/> is the system error, if any.</summary>
public sealed record RuleWarning(RuleWarningKind Kind, string Detail = "");

public sealed record RuleLoadResult(IReadOnlyList<CleanupRule> Rules, IReadOnlyList<RuleWarning> Warnings);

/// <summary>Loads the built-in rules and merges the optional rules.user.json on top, matched by id.</summary>
public static class RuleLoader
{
    public const string UserFileName = "rules.user.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    public static RuleLoadResult Load(string? userDirectory)
    {
        string? userJson = null;
        var warnings = new List<RuleWarning>();

        if (userDirectory is not null)
        {
            var userPath = Path.Combine(userDirectory, UserFileName);
            if (File.Exists(userPath))
            {
                try
                {
                    userJson = File.ReadAllText(userPath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    warnings.Add(new(RuleWarningKind.UserFileIgnored, ex.Message));
                }
            }
        }

        var merged = Merge(ReadBuiltIn(), userJson);
        return merged with { Warnings = [.. warnings, .. merged.Warnings] };
    }

    public static string ReadBuiltIn()
    {
        using var stream = typeof(RuleLoader).Assembly.GetManifestResourceStream("CacheSweep.Core.rules.json")
            ?? throw new InvalidOperationException("Embedded rules.json is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>A broken user file is reported as a warning and ignored; the built-in rules still apply.</summary>
    public static RuleLoadResult Merge(string builtInJson, string? userJson)
    {
        var warnings = new List<RuleWarning>();
        var rules = Parse(builtInJson);

        if (userJson is not null)
        {
            try
            {
                foreach (var rule in Parse(userJson))
                {
                    if (string.IsNullOrWhiteSpace(rule.Id))
                    {
                        warnings.Add(new(RuleWarningKind.MissingId));
                        continue;
                    }

                    var index = rules.FindIndex(r => string.Equals(r.Id, rule.Id, StringComparison.OrdinalIgnoreCase));
                    if (index >= 0)
                        rules[index] = rule;
                    else
                        rules.Add(rule);
                }
            }
            catch (JsonException ex)
            {
                warnings.Add(new(RuleWarningKind.UserFileIgnored, ex.Message));
            }
        }

        return new RuleLoadResult(rules, warnings);
    }

    private static List<CleanupRule> Parse(string json)
    {
        var rules = JsonSerializer.Deserialize<List<CleanupRule?>>(json, Options) ?? [];
        return rules.OfType<CleanupRule>().Select(Normalize).ToList();
    }

    private static CleanupRule Normalize(CleanupRule rule) => rule with
    {
        // Review-only and informational rules never carry a destructive action.
        Action = rule.Safety is Safety.ReviewOnly or Safety.Info ? CleanAction.None : rule.Action,
        Paths = rule.Paths ?? [],
        // An explicit null in the file must not reach the UI.
        Category = rule.Category ?? LocalizedText.Empty,
        Name = rule.Name ?? LocalizedText.Empty,
        Description = rule.Description ?? LocalizedText.Empty,
        Consequence = rule.Consequence ?? LocalizedText.Empty,
        Pattern = string.IsNullOrWhiteSpace(rule.Pattern) ? "*" : rule.Pattern,
        MinAgeDays = Math.Max(0, rule.MinAgeDays),
        KeepNewest = Math.Max(0, rule.KeepNewest)
    };
}
