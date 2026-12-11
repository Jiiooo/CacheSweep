using System.Text.Json;
using System.Text.Json.Serialization;
using CacheSweep.Core.Platform;
using CacheSweep.Core.Rules;

namespace CacheSweep.Core.Knowledge;

/// <summary>Advice shown to the user. It never selects or deletes anything.</summary>
public enum DeleteHint
{
    /// <summary>Do not delete it by hand.</summary>
    No,

    /// <summary>Possible, but something is lost or has to be rebuilt, or a tool should do it.</summary>
    Careful,

    /// <summary>Recreated or downloaded again when needed.</summary>
    Yes
}

/// <summary>What a well-known folder is, as written in knowledge.json.</summary>
public sealed record KnownFolder
{
    /// <summary>Same syntax as rule paths: variables and one-level "*" wildcards.</summary>
    public IReadOnlyList<string> Paths { get; init; } = [];

    public string Owner { get; init; } = "";
    public DeleteHint SafeToDelete { get; init; } = DeleteHint.No;
    public LocalizedText Description { get; init; } = LocalizedText.Empty;
}

/// <summary>The known folders that exist on this machine, looked up by path.</summary>
public sealed class KnowledgeIndex
{
    private readonly Dictionary<string, KnownFolder> _folders;

    internal KnowledgeIndex(Dictionary<string, KnownFolder> folders) => _folders = folders;

    public KnownFolder? Find(string path) =>
        _folders.GetValueOrDefault(Path.TrimEndingDirectorySeparator(path));
}

public static class KnowledgeBase
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    public static IReadOnlyList<KnownFolder> LoadBuiltIn()
    {
        using var stream = typeof(KnowledgeBase).Assembly.GetManifestResourceStream("CacheSweep.Core.knowledge.json")
            ?? throw new InvalidOperationException("Embedded knowledge.json is missing.");
        return JsonSerializer.Deserialize<List<KnownFolder>>(stream, Options) ?? [];
    }

    /// <summary>Expands every pattern once. Where two entries match a folder, the first one wins.</summary>
    public static KnowledgeIndex Index(IEnumerable<KnownFolder> entries, PathExpander expander)
    {
        var folders = new Dictionary<string, KnownFolder>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            foreach (var path in entry.Paths.SelectMany(expander.Expand))
                folders.TryAdd(Path.TrimEndingDirectorySeparator(path), entry);
        }

        return new KnowledgeIndex(folders);
    }
}
