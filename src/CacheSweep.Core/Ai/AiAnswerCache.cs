using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CacheSweep.Core.Ai;

/// <summary>
/// Remembers what the model said about a folder, so asking again is instant. Only a hash of the question and the
/// answer text are written, in %LOCALAPPDATA%\CacheSweep\ai-cache.json. Entries older than 30 days are dropped,
/// the least recently used go first once there are more than 500, and a broken file is simply replaced.
/// A cached answer is still only text: it is shown with the same "AI guess" label as a fresh one.
/// </summary>
public sealed class AiAnswerCache(string path, Func<DateTimeOffset> now, int maxEntries = AiAnswerCache.DefaultMaxEntries,
    TimeSpan? lifetime = null)
{
    public const int DefaultMaxEntries = 500;
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromDays(30);

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };
    private readonly object _gate = new();
    private readonly TimeSpan _lifetime = lifetime ?? DefaultLifetime;

    // Least recently used first.
    private List<Entry>? _entries;

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "CacheSweep", "ai-cache.json");

    public int Count
    {
        get
        {
            lock (_gate)
                return Load().Count;
        }
    }

    /// <summary>
    /// The key is a hash of the model file, the language and the redacted question: path, largest subfolders and
    /// the size in a power-of-two bucket, so a folder that changed a lot gets a new answer.
    /// </summary>
    public static string KeyOf(string modelFileName, FolderQuestion question)
    {
        var bucket = (int)Math.Floor(Math.Log2(Math.Max(question.Bytes, 1)));
        var text = string.Join('\n', new[] { modelFileName, question.Language, question.Path, bucket.ToString(System.Globalization.CultureInfo.InvariantCulture) }
            .Concat(question.Children));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    }

    public string? Get(string key)
    {
        lock (_gate)
        {
            var entries = Load();
            var index = entries.FindIndex(e => e.Key == key);
            if (index < 0)
                return null;

            var entry = entries[index];
            entries.RemoveAt(index);
            entries.Add(entry);
            Save(entries);
            return entry.Text;
        }
    }

    public void Put(string key, string text)
    {
        lock (_gate)
        {
            var entries = Load();
            entries.RemoveAll(e => e.Key == key);
            entries.Add(new Entry(key, text, now()));
            if (entries.Count > maxEntries)
                entries.RemoveRange(0, entries.Count - maxEntries);
            Save(entries);
        }
    }

    /// <summary>Forgets everything, in memory and on disk.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _entries = [];
            try
            {
                File.Delete(path);
                File.Delete(path + ".tmp");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A cache that cannot be deleted is still empty in memory; the next write replaces it.
            }
        }
    }

    private List<Entry> Load()
    {
        if (_entries is null)
        {
            try
            {
                var file = JsonSerializer.Deserialize<CacheFile>(File.ReadAllText(path), Options);
                _entries = file is { Version: 1, Entries: not null }
                    ? file.Entries.Where(e => !string.IsNullOrEmpty(e.Key) && !string.IsNullOrWhiteSpace(e.Text)).ToList()
                    : [];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // Missing or broken: start empty, and the next write replaces the file.
                _entries = [];
            }
        }

        _entries.RemoveAll(e => now() - e.Created > _lifetime);
        return _entries;
    }

    // Written next to the file and moved over it, so a crash never leaves half a file.
    private void Save(List<Entry> entries)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(new CacheFile(1, entries), Options));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The answer is still cached in memory for this run.
        }
    }

    private sealed record CacheFile(int Version, List<Entry>? Entries);

    private sealed record Entry(string Key, string Text, DateTimeOffset Created);
}
