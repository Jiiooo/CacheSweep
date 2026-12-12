using CacheSweep.Core.Ai;
using CacheSweep.Core.Exploring;
using CacheSweep.Core.Knowledge;

namespace CacheSweep.Core.Tests;

public sealed class AiCacheTests : IDisposable
{
    private readonly Sandbox _box = new();
    private DateTimeOffset _now = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

    public void Dispose() => _box.Dispose();

    private string CachePath => _box.PathOf("ai-cache.json");

    private AiAnswerCache Cache(int max = 500) => new(CachePath, () => _now, max);

    private static FolderQuestion Question(string path = @"%USERPROFILE%\.thing", long bytes = 3_000_000_000,
        string language = "en", params string[] children) =>
        new(path, children.Length == 0 ? ["cache", "logs"] : children, bytes, language);

    private static string Key(FolderQuestion question, string model = "model.gguf") => AiAnswerCache.KeyOf(model, question);

    [Fact]
    public void A_stored_answer_is_found_again_also_by_a_new_cache_reading_the_file()
    {
        Cache().Put(Key(Question()), "It is a tool cache.");

        Assert.Equal("It is a tool cache.", Cache().Get(Key(Question())));
    }

    [Fact]
    public void Another_folder_content_or_a_much_different_size_is_a_miss()
    {
        var cache = Cache();
        cache.Put(Key(Question()), "answer");

        Assert.Null(cache.Get(Key(Question(children: ["cache", "logs", "new-thing"]))));
        Assert.Null(cache.Get(Key(Question(bytes: 30_000_000_000))));
        Assert.Null(cache.Get(Key(Question(path: @"%USERPROFILE%\.other"))));
        Assert.Equal("answer", cache.Get(Key(Question(bytes: 3_100_000_000))));
    }

    [Fact]
    public void Another_language_or_model_is_a_miss()
    {
        var cache = Cache();
        cache.Put(Key(Question()), "answer");

        Assert.Null(cache.Get(Key(Question(language: "id"))));
        Assert.Null(cache.Get(Key(Question(), model: "other.gguf")));
    }

    [Fact]
    public void An_answer_expires_after_thirty_days()
    {
        var cache = Cache();
        cache.Put(Key(Question()), "answer");

        _now = _now.AddDays(29);
        Assert.Equal("answer", cache.Get(Key(Question())));

        _now = _now.AddDays(2);
        Assert.Null(cache.Get(Key(Question())));
        Assert.Equal(0, cache.Count);
    }

    [Fact]
    public void Only_the_most_recently_used_entries_are_kept()
    {
        var cache = Cache(max: 3);
        cache.Put("a", "1");
        cache.Put("b", "2");
        cache.Put("c", "3");
        Assert.Equal("1", cache.Get("a"));

        cache.Put("d", "4");

        Assert.Equal(3, cache.Count);
        Assert.Null(cache.Get("b"));
        Assert.Equal("1", cache.Get("a"));
        Assert.Equal("3", cache.Get("c"));
        Assert.Equal("4", cache.Get("d"));
    }

    [Fact]
    public void The_default_cap_is_five_hundred()
    {
        var cache = Cache();
        for (var i = 0; i < 520; i++)
            cache.Put($"key{i}", "x");

        Assert.Equal(500, cache.Count);
        Assert.Equal(500, Cache().Count);
        Assert.Null(cache.Get("key0"));
        Assert.Equal("x", cache.Get("key519"));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    [InlineData("[1,2,3]")]
    [InlineData("""{"Version":99,"Entries":[]}""")]
    [InlineData("""{"Version":1,"Entries":[{"Key":null,"Text":5}]}""")]
    public void A_corrupt_file_is_ignored_and_then_rebuilt(string content)
    {
        File.WriteAllText(CachePath, content);
        var cache = Cache();

        Assert.Null(cache.Get("a"));
        cache.Put("a", "fresh");

        Assert.Equal("fresh", Cache().Get("a"));
    }

    [Fact]
    public void Clearing_removes_everything_from_memory_and_disk()
    {
        var cache = Cache();
        cache.Put("a", "1");
        Assert.True(File.Exists(CachePath));

        cache.Clear();

        Assert.False(File.Exists(CachePath));
        Assert.Null(cache.Get("a"));
        Assert.Null(Cache().Get("a"));
    }

    [Fact]
    public void Writing_leaves_no_temporary_file_and_the_file_has_hashes_not_paths()
    {
        Cache().Put(Key(Question(@"C:\Users\someone\secret")), "answer");

        Assert.False(File.Exists(CachePath + ".tmp"));
        var text = File.ReadAllText(CachePath);
        Assert.DoesNotContain("secret", text);
        Assert.DoesNotContain("someone", text);
    }

    [Fact]
    public void The_cache_is_unusable_without_failing_when_its_folder_cannot_be_written()
    {
        var blocked = _box.File_("file.txt");
        var cache = new AiAnswerCache(Path.Combine(blocked, "ai-cache.json"), () => _now);

        cache.Put("a", "1");

        Assert.Equal("1", cache.Get("a"));
    }

    // The advisor, with a model that is only a counter.

    private sealed class CountingExplainer(string answer) : IFolderExplainer
    {
        public int Calls { get; private set; }

        public Task<string> ExplainAsync(FolderQuestion question, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(answer);
        }
    }

    private async Task<FolderNode> Folder(params string[] children)
    {
        foreach (var child in children)
            _box.File_(Path.Combine("thing", child, "f.bin"), 100);
        return await new FolderExplorer(new CacheSweep.Core.Platform.PhysicalFileSystem()).ExploreAsync(_box.PathOf("thing"));
    }

    [Fact]
    public async Task The_second_question_is_answered_from_the_cache_and_ask_again_bypasses_it()
    {
        var model = new CountingExplainer("A cache.");
        var advisor = new FolderAdvisor(model, TimeSpan.FromSeconds(5), Cache(), "m.gguf");

        var first = await advisor.AskAsync(await Folder("a"), null, "en", "bob", @"C:\Users\bob", default);
        var second = await advisor.AskAsync(await Folder("a"), null, "en", "bob", @"C:\Users\bob", default);
        var again = await advisor.AskAsync(await Folder("a"), null, "en", "bob", @"C:\Users\bob", default, bypassCache: true);

        Assert.False(first!.Cached);
        Assert.True(second!.Cached);
        Assert.Equal("A cache.", second.Text);
        Assert.False(again!.Cached);
        Assert.Equal(2, model.Calls);
    }

    [Fact]
    public async Task A_cached_answer_is_still_a_review_only_guess_and_a_changed_folder_asks_the_model()
    {
        var model = new CountingExplainer("A cache.");
        var advisor = new FolderAdvisor(model, TimeSpan.FromSeconds(5), Cache(), "m.gguf");
        await advisor.AskAsync(await Folder("a"), null, "en", "bob", @"C:\Users\bob", default);

        var cached = await advisor.AskAsync(await Folder("a"), null, "en", "bob", @"C:\Users\bob", default);
        await advisor.AskAsync(await Folder("a", "b"), null, "en", "bob", @"C:\Users\bob", default);

        Assert.Equal(CacheSweep.Core.Rules.Safety.ReviewOnly, cached!.Safety);
        Assert.Equal(2, model.Calls);
    }

    [Fact]
    public async Task An_empty_or_failed_answer_is_never_cached()
    {
        var model = new CountingExplainer("   ");
        var cache = Cache();
        var advisor = new FolderAdvisor(model, TimeSpan.FromSeconds(5), cache, "m.gguf");

        Assert.Null(await advisor.AskAsync(await Folder("a"), null, "en", "bob", @"C:\Users\bob", default));

        Assert.Equal(0, cache.Count);
    }
}
