using System.Text.Json;
using System.Text.Json.Serialization;

namespace CacheSweep.Core.Rules;

/// <summary>
/// A user-visible rule text. In JSON it is either a plain string (used for every language)
/// or an object keyed by language code, such as {"en": "...", "id": "..."}.
/// </summary>
[JsonConverter(typeof(LocalizedTextConverter))]
public sealed class LocalizedText
{
    private const string AnyLanguage = "";

    private readonly Dictionary<string, string> _values;

    private LocalizedText(Dictionary<string, string> values) => _values = values;

    public static LocalizedText Empty { get; } = new([]);

    public static implicit operator LocalizedText(string? text) =>
        string.IsNullOrEmpty(text) ? Empty : new(new() { [AnyLanguage] = text });

    public static LocalizedText From(IEnumerable<KeyValuePair<string, string?>> values)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (language, text) in values)
        {
            if (!string.IsNullOrEmpty(text))
                map[language] = text;
        }

        return new LocalizedText(map);
    }

    /// <summary>The requested language, then the plain string, English, Indonesian, and anything else.</summary>
    public string For(string language) =>
        _values.GetValueOrDefault(language)
        ?? _values.GetValueOrDefault(AnyLanguage)
        ?? _values.GetValueOrDefault(AppLanguage.English)
        ?? _values.GetValueOrDefault(AppLanguage.Indonesian)
        ?? _values.Values.FirstOrDefault()
        ?? "";

    public override string ToString() => For(AppLanguage.English);
}

internal sealed class LocalizedTextConverter : JsonConverter<LocalizedText>
{
    public override LocalizedText Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
            return reader.GetString();

        if (reader.TokenType != JsonTokenType.StartObject)
            throw new JsonException("A rule text must be a string or an object keyed by language code.");

        var values = JsonSerializer.Deserialize<Dictionary<string, string?>>(ref reader, options)!;
        return LocalizedText.From(values);
    }

    public override void Write(Utf8JsonWriter writer, LocalizedText value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}
