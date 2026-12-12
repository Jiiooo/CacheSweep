using System.Text.Json;

namespace CacheSweep.Core;

/// <summary>User preferences, kept in %LOCALAPPDATA%\CacheSweep\settings.json.</summary>
public sealed record AppSettings
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public string? Language { get; init; }

    /// <summary>Ask GitHub once a day whether a newer release exists. On by default.</summary>
    public bool UpdateCheck { get; init; } = true;

    public DateTimeOffset? LastUpdateCheck { get; init; }

    /// <summary>The newest "v*" tag the last check saw, so the banner can come back without another request.</summary>
    public string? LatestRelease { get; init; }

    /// <summary>The release the user closed the banner for.</summary>
    public string? DismissedRelease { get; init; }

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "CacheSweep", "settings.json");

    /// <summary>A missing, unreadable or broken file gives the defaults.</summary>
    public static AppSettings Load(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new AppSettings();
        }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, Options));
    }
}
