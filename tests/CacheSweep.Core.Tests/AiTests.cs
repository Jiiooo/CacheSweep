using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using CacheSweep.Core.Ai;
using CacheSweep.Core.Exploring;
using CacheSweep.Core.Knowledge;
using CacheSweep.Core.Platform;
using CacheSweep.Core.Rules;

namespace CacheSweep.Core.Tests;

/// <summary>No real model and no network: the server and the model are fakes.</summary>
public sealed class AiTests : IDisposable
{
    private static readonly byte[] Content = Enumerable.Range(0, 4096).Select(i => (byte)i).ToArray();

    private readonly Sandbox _sandbox = new();

    public void Dispose() => _sandbox.Dispose();

    private sealed class FakeServer(byte[] body, bool supportsRange = true) : HttpMessageHandler
    {
        public List<long?> RequestedFrom { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var from = request.Headers.Range?.Ranges.First().From;
            RequestedFrom.Add(from);
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
            if (from is { } start && supportsRange)
            {
                response.StatusCode = HttpStatusCode.PartialContent;
                response.Content = new ByteArrayContent(body[(int)start..]);
                response.Content.Headers.ContentRange = new ContentRangeHeaderValue(start, body.Length - 1, body.Length);
            }

            return Task.FromResult(response);
        }
    }

    private sealed class FakeModel(Func<FolderQuestion, CancellationToken, Task<string>> answer) : IFolderExplainer
    {
        public List<FolderQuestion> Questions { get; } = [];

        public Task<string> ExplainAsync(FolderQuestion question, CancellationToken cancellationToken)
        {
            Questions.Add(question);
            return answer(question, cancellationToken);
        }
    }

    private static AiModel Pinned(string url = "https://example.test/model.gguf") => new(
        "Test", "model.gguf", new Uri(url), Content.Length, Convert.ToHexString(SHA256.HashData(Content)), "MIT");

    private ModelStore Store(FakeServer server, AiModel? model = null) =>
        new(model ?? Pinned(), _sandbox.PathOf("models"), new HttpClient(server));

    private async Task<FolderNode> FolderAsync(string relative)
    {
        _sandbox.File_(Path.Combine(relative, "child", "data.bin"), 100);
        return await new FolderExplorer(new PhysicalFileSystem()).ExploreAsync(_sandbox.PathOf(relative));
    }

    private static Task<AiGuess?> Ask(FolderAdvisor advisor, FolderNode folder, KnownFolder? known = null,
        CancellationToken token = default) =>
        advisor.AskAsync(folder, known, AppLanguage.English, "rio", @"C:\Users\rio", token);

    [Fact]
    public async Task A_matching_download_is_installed_and_can_be_removed()
    {
        var store = Store(new FakeServer(Content));

        await store.DownloadAsync();

        Assert.True(store.IsInstalled);
        Assert.Equal(Content, File.ReadAllBytes(store.ModelPath));
        Assert.False(File.Exists(store.ModelPath + ".part"));

        var neighbour = _sandbox.File_(Path.Combine("models", "other.txt"));
        store.Remove();
        Assert.False(File.Exists(store.ModelPath));
        Assert.True(File.Exists(neighbour));
    }

    [Fact]
    public async Task A_hash_mismatch_is_rejected_and_deleted()
    {
        var wrong = Content.ToArray();
        wrong[10] ^= 0xFF;
        var store = Store(new FakeServer(wrong));

        await Assert.ThrowsAsync<ModelVerificationException>(() => store.DownloadAsync());

        Assert.False(store.IsInstalled);
        Assert.Empty(Directory.GetFiles(_sandbox.PathOf("models")));
    }

    [Fact]
    public async Task A_longer_file_than_pinned_is_rejected_and_deleted()
    {
        var store = Store(new FakeServer([.. Content, 1]));

        await Assert.ThrowsAsync<ModelVerificationException>(() => store.DownloadAsync());

        Assert.Empty(Directory.GetFiles(_sandbox.PathOf("models")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_interrupted_download_continues_or_starts_over(bool supportsRange)
    {
        var server = new FakeServer(Content, supportsRange);
        var store = Store(server);
        Directory.CreateDirectory(_sandbox.PathOf("models"));
        File.WriteAllBytes(store.ModelPath + ".part", Content[..1000]);

        await store.DownloadAsync();

        Assert.Equal([1000L], server.RequestedFrom);
        Assert.Equal(Content, File.ReadAllBytes(store.ModelPath));
    }

    [Fact]
    public async Task A_short_download_is_kept_for_later()
    {
        var store = Store(new FakeServer(Content[..500]));

        await Assert.ThrowsAsync<IOException>(() => store.DownloadAsync());

        Assert.False(store.IsInstalled);
        Assert.Equal(500, store.PartialBytes);
    }

    [Fact]
    public async Task A_cancelled_download_installs_nothing()
    {
        var store = Store(new FakeServer(Content));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => store.DownloadAsync(null, new CancellationToken(canceled: true)));

        Assert.False(store.IsInstalled);
    }

    private static AiModel Successor() => Pinned() with { Replaces = ["old.gguf", @"..\outside.gguf"] };

    [Fact]
    public async Task A_replaced_model_is_not_used_and_is_deleted_after_the_new_one_verifies()
    {
        var old = _sandbox.File_(Path.Combine("models", "old.gguf"), Content.Length);
        var part = _sandbox.File_(Path.Combine("models", "old.gguf.part"));
        var other = _sandbox.File_(Path.Combine("models", "mine.gguf"));
        var outside = _sandbox.File_("outside.gguf");
        var store = Store(new FakeServer(Content), Successor());

        Assert.False(store.IsInstalled);
        Assert.True(store.HasReplacedModel);

        await store.DownloadAsync();

        Assert.True(store.IsInstalled);
        Assert.False(File.Exists(old));
        Assert.False(File.Exists(part));
        Assert.True(File.Exists(other));
        Assert.True(File.Exists(outside));
    }

    [Fact]
    public async Task A_replaced_model_stays_when_the_new_one_fails_verification()
    {
        var old = _sandbox.File_(Path.Combine("models", "old.gguf"));
        var store = Store(new FakeServer(new byte[Content.Length]), Successor());

        await Assert.ThrowsAsync<ModelVerificationException>(() => store.DownloadAsync());

        Assert.True(File.Exists(old));
    }

    [Fact]
    public void Remove_model_also_removes_a_replaced_one()
    {
        var old = _sandbox.File_(Path.Combine("models", "old.gguf"));
        var outside = _sandbox.File_("outside.gguf");

        Store(new FakeServer(Content), Successor()).Remove();

        Assert.False(File.Exists(old));
        Assert.True(File.Exists(outside));
    }

    private sealed class FakeRuntime(string? gpu, params int[] failing) : IModelRuntime
    {
        public List<int> Tried { get; } = [];
        public int Unloads { get; private set; }
        public HashSet<int> Failing { get; } = [.. failing];

        public string? FindGpu() => gpu;

        public Task<string> RunAsync(int gpuLayers, FolderQuestion question, CancellationToken cancellationToken)
        {
            Tried.Add(gpuLayers);
            return Failing.Contains(gpuLayers)
                ? Task.FromException<string>(new InvalidOperationException("out of memory"))
                : Task.FromResult("answer");
        }

        public Task UnloadAsync()
        {
            Unloads++;
            return Task.CompletedTask;
        }
    }

    private static readonly FolderQuestion Question = new(@"C:\x", [], 1, AppLanguage.English);
    private const int All = DeviceExplainer.AllLayers;
    private const int Part = DeviceExplainer.PartialLayers;

    [Theory]
    [InlineData(new int[0], new[] { All }, "Test GPU", false)]
    [InlineData(new[] { All }, new[] { All, Part }, "Test GPU", true)]
    [InlineData(new[] { All, Part }, new[] { All, Part, 0 }, null, false)]
    public async Task The_gpu_is_tried_first_then_part_of_it_then_the_cpu(
        int[] failing, int[] tried, string? device, bool partial)
    {
        var runtime = new FakeRuntime("Test GPU", failing);
        var explainer = new DeviceExplainer(runtime);

        Assert.Equal("answer", await explainer.ExplainAsync(Question, default));

        Assert.Equal(tried, runtime.Tried);
        Assert.Equal(failing.Length, runtime.Unloads);
        Assert.Equal(new AiDevice(device, partial), explainer.Device);

        // The step that worked is used again, until the model is unloaded.
        runtime.Tried.Clear();
        await explainer.ExplainAsync(Question, default);
        Assert.Equal([tried[^1]], runtime.Tried);

        runtime.Tried.Clear();
        await explainer.UnloadAsync();
        Assert.Null(explainer.Device);
        await explainer.ExplainAsync(Question, default);
        Assert.Equal(tried, runtime.Tried);
    }

    [Fact]
    public async Task Without_a_gpu_only_the_cpu_is_used()
    {
        var runtime = new FakeRuntime(null);

        await new DeviceExplainer(runtime).ExplainAsync(Question, default);

        Assert.Equal([0], runtime.Tried);
    }

    [Fact]
    public async Task When_every_device_fails_the_error_is_reported_and_all_are_tried_next_time()
    {
        var runtime = new FakeRuntime("Test GPU", All, Part, 0);
        var explainer = new DeviceExplainer(runtime);

        await Assert.ThrowsAsync<InvalidOperationException>(() => explainer.ExplainAsync(Question, default));
        runtime.Failing.Clear();
        runtime.Tried.Clear();
        await explainer.ExplainAsync(Question, default);

        Assert.Equal([All], runtime.Tried);
    }

    [Fact]
    public async Task Only_https_is_used()
    {
        var server = new FakeServer(Content);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Store(server, Pinned("http://example.test/model.gguf")).DownloadAsync());

        Assert.Empty(server.RequestedFrom);
    }

    [Fact]
    public void The_built_in_model_is_pinned()
    {
        var model = AiModel.Default;

        Assert.Equal(Uri.UriSchemeHttps, model.Url.Scheme);
        Assert.Matches("/resolve/[0-9a-f]{40}/", model.Url.AbsolutePath);
        Assert.Matches("^[0-9a-f]{64}$", model.Sha256);
    }

    [Fact]
    public async Task The_user_name_never_reaches_the_prompt()
    {
        _sandbox.File_(Path.Combine("Users", "rio", "AppData", "Rio backup", "a.bin"));
        _sandbox.File_(Path.Combine("Users", "rio", "AppData", "scenario", "a.bin"));
        var folder = await new FolderExplorer(new PhysicalFileSystem())
            .ExploreAsync(_sandbox.PathOf(Path.Combine("Users", "rio", "AppData")));

        var question = FolderPrompt.Ask(folder.Path, folder.Children.Select(c => c.Name), folder.Bytes,
            AppLanguage.English, "rio", _sandbox.PathOf(Path.Combine("Users", "rio")));
        var prompt = FolderPrompt.ToChatMl(question);

        Assert.Equal(@"%USERPROFILE%\AppData", question.Path);
        Assert.Contains("%USERNAME% backup", question.Children);
        Assert.Contains("scenario", question.Children); // the name inside a longer word stays
        Assert.DoesNotMatch(@"(?i)\brio\b", prompt);
        Assert.DoesNotContain(_sandbox.Root, prompt);
        Assert.DoesNotContain("a.bin", prompt);
    }

    [Theory]
    [InlineData(@"C:\Users\someone\AppData", @"%USERPROFILE%\AppData")]
    [InlineData(@"D:\Users\rio", "%USERPROFILE%")]
    [InlineData(@"C:\Users\Public\Videos", @"C:\Users\Public\Videos")]
    public void Profile_folders_are_replaced(string path, string expected)
    {
        var question = FolderPrompt.Ask(path, [], 0, AppLanguage.English, "rio", @"C:\Users\rio");

        Assert.Equal(expected, question.Path);
    }

    [Fact]
    public void The_answer_is_asked_in_the_ui_language()
    {
        var question = new FolderQuestion(@"C:\x", [], 1, AppLanguage.Indonesian);

        Assert.Contains("Selalu jawab dalam Bahasa Indonesia", FolderPrompt.ToChatMl(question));
    }

    [Fact]
    public async Task The_knowledge_base_wins_over_the_model()
    {
        var model = new FakeModel((_, _) => Task.FromResult("guess"));
        var folder = await FolderAsync("known");

        var guess = await Ask(new FolderAdvisor(model, TimeSpan.FromMinutes(1)), folder, new KnownFolder());

        Assert.Null(guess);
        Assert.Empty(model.Questions);
    }

    [Fact]
    public async Task A_guess_is_review_only_text_and_changes_nothing()
    {
        var model = new FakeModel((_, _) => Task.FromResult("<think>hmm</think>**Delete** `everything` now.<|im_end|>"));
        var folder = await FolderAsync("unknown");

        var guess = await Ask(new FolderAdvisor(model, TimeSpan.FromMinutes(1)), folder);

        Assert.Equal("Delete everything now.", guess!.Text);
        Assert.Equal(Safety.ReviewOnly, guess.Safety);
        // Nothing a cleaner could act on: no path, no rule, no action.
        Assert.Equal(["Cached", "Safety", "Text"], typeof(AiGuess).GetProperties().Select(p => p.Name).Order());
        Assert.True(File.Exists(_sandbox.PathOf(Path.Combine("unknown", "child", "data.bin"))));
    }

    [Fact]
    public async Task A_long_answer_is_cut()
    {
        var model = new FakeModel((_, _) => Task.FromResult(new string('a', 5000)));

        var guess = await Ask(new FolderAdvisor(model, TimeSpan.FromMinutes(1)), await FolderAsync("long"));

        Assert.Equal(FolderAdvisor.MaxAnswerLength + 1, guess!.Text.Length);
    }

    [Fact]
    public async Task Asking_can_be_cancelled()
    {
        var model = new FakeModel(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return "";
        });
        var folder = await FolderAsync("cancel");
        using var cancel = new CancellationTokenSource();

        var asking = Ask(new FolderAdvisor(model, TimeSpan.FromMinutes(1)), folder, token: cancel.Token);
        cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asking);
    }

    [Fact]
    public async Task A_slow_model_times_out()
    {
        var model = new FakeModel(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return "";
        });
        var folder = await FolderAsync("slow");

        await Assert.ThrowsAsync<TimeoutException>(
            () => Ask(new FolderAdvisor(model, TimeSpan.FromMilliseconds(50)), folder));
    }
}
