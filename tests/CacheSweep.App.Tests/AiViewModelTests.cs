using CacheSweep.App.ViewModels;
using CacheSweep.Core.Ai;

namespace CacheSweep.App.Tests;

public sealed class AiViewModelTests : LanguageTest
{
    private readonly Sandbox _box = new();
    private readonly FakeDialogs _dialogs = new();

    public override void Dispose()
    {
        base.Dispose();
        _box.Dispose();
    }

    [Fact]
    public void Removing_the_AI_deletes_the_model_files_and_the_runtime_folder_only_after_a_yes()
    {
        var version = AiRuntime.Default.Version;
        _box.File_(Path.Combine("models", AiModel.Default.FileName + ".part"), 10);
        var library = _box.File_(Path.Combine("runtime", version, "avx2", "llama.dll"));
        var neighbour = _box.File_(Path.Combine("models", "other.txt"));
        var ai = new AiViewModel(_box.PathOf("models"), _dialogs);
        Assert.True(ai.RemoveCommand.CanExecute(null));

        PumpContext.Run(async () => await ai.RemoveCommand.ExecuteAsync(null));
        Assert.True(File.Exists(library));

        _dialogs.Answer = true;
        PumpContext.Run(async () => await ai.RemoveCommand.ExecuteAsync(null));

        Assert.False(Directory.Exists(_box.PathOf("runtime")));
        Assert.False(File.Exists(Path.Combine(_box.PathOf("models"), AiModel.Default.FileName + ".part")));
        Assert.True(File.Exists(neighbour));
        Assert.Contains(Path.Combine(_box.PathOf("runtime"), version), _dialogs.Questions.First());
    }

    [Fact]
    public void Without_the_model_the_download_text_is_for_the_model_and_includes_the_runtime()
    {
        var ai = new AiViewModel(_box.PathOf("models"), _dialogs);

        Assert.StartsWith("Download AI model", ai.DownloadText);
        Assert.True(ai.CanDownloadModel);
    }

    [Fact]
    public void Removing_the_AI_also_clears_the_answer_cache()
    {
        _box.File_(Path.Combine("models", AiModel.Default.FileName + ".part"), 10);
        var cachePath = _box.PathOf("ai-cache.json");
        new AiAnswerCache(cachePath, () => DateTimeOffset.UtcNow).Put("key", "answer");
        var ai = new AiViewModel(_box.PathOf("models"), _dialogs);

        _dialogs.Answer = true;
        PumpContext.Run(async () => await ai.RemoveCommand.ExecuteAsync(null));

        Assert.DoesNotContain("fail", ai.State, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(cachePath));
    }

    [Fact]
    public void Declining_the_removal_keeps_the_answer_cache()
    {
        _box.File_(Path.Combine("models", AiModel.Default.FileName + ".part"), 10);
        var cachePath = _box.PathOf("ai-cache.json");
        new AiAnswerCache(cachePath, () => DateTimeOffset.UtcNow).Put("key", "answer");
        var ai = new AiViewModel(_box.PathOf("models"), _dialogs);

        PumpContext.Run(async () => await ai.RemoveCommand.ExecuteAsync(null));

        Assert.True(File.Exists(cachePath));
    }
}
