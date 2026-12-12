using System.IO;
using System.Net.Http;
using CacheSweep.App.Ai;
using CacheSweep.App.Localization;
using CacheSweep.App.Services;
using CacheSweep.Core.Ai;
using CacheSweep.Core.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CacheSweep.App.ViewModels;

/// <summary>The optional local AI of the explorer tab: its model file and its guesses.</summary>
public sealed partial class AiViewModel : ObservableObject
{
    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(120);

    private readonly AiSetup _setup;
    private readonly ModelStore _store;
    private readonly IDialogService _dialogs;
    private readonly DeviceExplainer _explainer;
    private readonly FolderAdvisor _advisor;
    private readonly AiAnswerCache _cache;

    // Guesses shown in this run. The answer cache (ai-cache.json) is what lets them come back instantly later.
    private readonly Dictionary<(string Path, string Language), AiGuess> _guesses = [];

    // Set by "Ask again": the next explanation skips the cache. Read and cleared at the start of the command.
    private bool _bypassCache;

    // Kept as a function so it can be worded again in another language.
    private Func<string>? _message;

    /// <param name="modelDirectory">Where the model file lives; null is the real folder. The runtime goes in
    /// a "runtime" folder next to it.</param>
    public AiViewModel(string? modelDirectory = null, IDialogService? dialogs = null, HttpClient? http = null)
    {
        _dialogs = dialogs ?? new WpfDialogService();
        http ??= new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        var models = modelDirectory ?? ModelStore.DefaultDirectory;
        var runtimeRoot = modelDirectory is null
            ? RuntimeStore.DefaultRoot
            : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(modelDirectory)) ?? models, "runtime");
        _store = new ModelStore(AiModel.Default, models, http);
        var runtime = new RuntimeStore(PinnedRuntime(), runtimeRoot, http);
        _setup = new AiSetup(_store, runtime);
        _explainer = new DeviceExplainer(new LlamaRuntime(_store.ModelPath, runtime.Folder));
        _cache = new AiAnswerCache(
            modelDirectory is null ? AiAnswerCache.DefaultPath
                : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(modelDirectory)) ?? models, "ai-cache.json"),
            () => DateTimeOffset.UtcNow);
        _advisor = new FolderAdvisor(_explainer, AnswerTimeout, _cache, _store.Model.FileName);
        _isInstalled = _setup.IsReady;
    }

    // In a debug build the environment variable CACHESWEEP_RUNTIME_ZIP can name a locally built archive. Only the
    // address changes: its size and SHA-256 still have to match the pinned ones. A release build ignores it.
    private static AiRuntime PinnedRuntime()
    {
#if DEBUG
        if (Environment.GetEnvironmentVariable("CACHESWEEP_RUNTIME_ZIP") is { Length: > 0 } local && File.Exists(local))
            return AiRuntime.Default with { Url = new Uri(Path.GetFullPath(local)) };
#endif
        return AiRuntime.Default;
    }

    /// <summary>A guess appeared, so the rows have to read it again.</summary>
    public event Action? GuessesChanged;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(State), nameof(CanDownloadModel), nameof(CanRemoveModel))]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand), nameof(RemoveCommand))]
    private bool _isInstalled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(CanDownloadModel), nameof(CanRemoveModel))]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand), nameof(RemoveCommand), nameof(ExplainCommand), nameof(AskAgainCommand))]
    private bool _isDownloading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(CanRemoveModel))]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand), nameof(ExplainCommand), nameof(AskAgainCommand))]
    private bool _isExplaining;

    [ObservableProperty] private double _percent;

    public bool IsBusy => IsDownloading || IsExplaining;
    public bool CanDownloadModel => !IsInstalled && !IsDownloading;
    public bool CanRemoveModel => _setup.HasFiles && !IsBusy;

    /// <summary>Only the runtime is offered when the model is already on disk.</summary>
    public string DownloadText => Text.Format(
        _store.IsInstalled ? "AiDownloadRuntime" : "AiDownload", Size(_setup.MissingBytes));

    public string State => _message?.Invoke()
        ?? (IsInstalled ? Ready()
            : Text.Get(_store.IsInstalled ? "AiNeedRuntime" : _store.HasReplacedModel ? "AiOldModel" : "AiNotInstalled"));

    private string Ready()
    {
        var ready = Text.Format("AiReady", _store.Model.Name);
        return _explainer.Device switch
        {
            null => ready,
            { Gpu: null } => $"{ready} CPU",
            { Partial: true } device => $"{ready} {Text.Format("AiGpuPartial", device.Gpu!)}",
            var device => $"{ready} GPU: {device.Gpu}"
        };
    }

    public string? GuessFor(string path) => _guesses.GetValueOrDefault((path, Text.Language))?.Text;

    /// <summary>The guess shown for this folder came from the answer cache, not from the model just now.</summary>
    public bool IsCached(string path) => _guesses.GetValueOrDefault((path, Text.Language))?.Cached == true;

    /// <summary>Explains the folder again with the model, even if there is a cached answer.</summary>
    [RelayCommand(CanExecute = nameof(CanExplain))]
    private Task AskAgainAsync(FolderRowViewModel? row)
    {
        _bypassCache = true;
        return ExplainCommand.ExecuteAsync(row);
    }

    public void Refresh() => OnPropertyChanged(string.Empty);

    private void Say(Func<string>? message)
    {
        _message = message;
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(CanRemoveModel));
        RemoveCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanDownloadModel))]
    private async Task DownloadAsync(CancellationToken cancellationToken)
    {
        var items = _setup.Missing;
        var list = string.Join(Environment.NewLine, items.Select(i =>
            Text.Format("AiDownloadItem", i.Name, Size(i.SizeBytes), i.Host, i.License)));
        var folders = string.Join(Environment.NewLine, items.Select(i =>
            i.Part == AiPart.Runtime ? _setup.Runtime.Folder : _store.ModelPath));
        if (!_dialogs.Confirm(Text.Format("AiDownloadConfirm", list, Size(_setup.MissingBytes), folders), "CacheSweep"))
            return;

        IsDownloading = true;
        Percent = 0;
        var progress = new Progress<AiSetupProgress>(p =>
        {
            // Reports are posted to the UI thread, so a late one can arrive after the download has ended.
            if (!IsDownloading)
                return;
            Percent = 100.0 * p.Bytes / p.TotalBytes;
            Say(p.Stage == ModelDownloadStage.Verifying
                ? () => Text.Get("AiVerifying")
                : () => Text.Format("AiDownloading", Size(p.Bytes), Size(p.TotalBytes)));
        });

        Func<string>? result = null;
        try
        {
            await Task.Run(() => _setup.DownloadAsync(progress, cancellationToken), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            result = () => Text.Get("AiDownloadCancelled");
        }
        catch (ModelVerificationException)
        {
            result = () => Text.Get("AiVerifyFailed");
        }
        catch (RuntimeArchiveException ex)
        {
            result = () => Text.Format("AiDownloadFailed", ex.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            result = () => Text.Format("AiDownloadFailed", ex.Message);
        }

        IsDownloading = false;
        IsInstalled = _setup.IsReady;
        Refresh();
        Say(result);
    }

    [RelayCommand(CanExecute = nameof(CanRemoveModel))]
    private async Task RemoveAsync()
    {
        if (!_dialogs.Confirm(Text.Format("AiRemoveConfirm", _store.ModelPath, _setup.Runtime.Folder), "CacheSweep"))
            return;

        Func<string>? result = null;
        try
        {
            await _explainer.UnloadAsync();
            _setup.Remove();
            _cache.Clear();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            result = () => Text.Format("AiRemoveFailed", ex.Message);
        }

        IsInstalled = _setup.IsReady;
        Refresh();
        Say(result);
    }

    private bool CanExplain(FolderRowViewModel? row) => !IsBusy;

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanExplain))]
    private async Task ExplainAsync(FolderRowViewModel? row, CancellationToken cancellationToken)
    {
        var bypassCache = _bypassCache;
        _bypassCache = false;
        if (row is null || row.IsKnown)
            return;

        if (!IsInstalled)
        {
            await DownloadCommand.ExecuteAsync(null);
            return;
        }

        var language = Text.Language;
        IsExplaining = true;
        Say(() => Text.Format("AiThinking", row.Name));

        Func<string>? result = null;
        try
        {
            var guess = await _advisor.AskAsync(row.Node, row.Known, language, Environment.UserName,
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), cancellationToken, bypassCache);
            if (guess is null)
                result = () => Text.Get("AiNoAnswer");
            else
                _guesses[(row.Path, language)] = guess;
        }
        catch (OperationCanceledException)
        {
            result = () => Text.Get("AiCancelled");
        }
        catch (TimeoutException)
        {
            result = () => Text.Get("AiTimeout");
        }
        catch (Exception ex) when (ex is DllNotFoundException or TypeInitializationException { InnerException: DllNotFoundException })
        {
            result = () => Text.Get("AiRuntimeMissing");
        }
        catch (Exception ex)
        {
            // Native loading and inference can fail in many ways, such as too little memory.
            result = () => Text.Format("AiFailed", ex.Message);
        }

        IsExplaining = false;
        Say(result);
        GuessesChanged?.Invoke();
    }

    private static string Size(long bytes) => SizeFormatter.Format(bytes, Text.Culture);
}
