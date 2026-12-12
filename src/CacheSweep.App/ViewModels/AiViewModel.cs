using System.IO;
using System.Net.Http;
using System.Windows;
using CacheSweep.App.Ai;
using CacheSweep.App.Localization;
using CacheSweep.Core.Ai;
using CacheSweep.Core.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CacheSweep.App.ViewModels;

/// <summary>The optional local AI of the explorer tab: its model file and its guesses.</summary>
public sealed partial class AiViewModel : ObservableObject
{
    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(120);

    private readonly ModelStore _store;
    private readonly DeviceExplainer _explainer;
    private readonly FolderAdvisor _advisor;

    // Guesses live only as long as the app; they are never saved.
    private readonly Dictionary<(string Path, string Language), AiGuess> _guesses = [];

    // Kept as a function so it can be worded again in another language.
    private Func<string>? _message;

    /// <param name="modelDirectory">Where the model file lives; null is the real folder.</param>
    public AiViewModel(string? modelDirectory = null)
    {
        var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        _store = new ModelStore(AiModel.Default, modelDirectory ?? ModelStore.DefaultDirectory, http);
        _explainer = new DeviceExplainer(new LlamaRuntime(_store.ModelPath));
        _advisor = new FolderAdvisor(_explainer, AnswerTimeout);
        _isInstalled = _store.IsInstalled;
    }

    /// <summary>A guess appeared, so the rows have to read it again.</summary>
    public event Action? GuessesChanged;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(State), nameof(CanDownloadModel), nameof(CanRemoveModel))]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand), nameof(RemoveCommand))]
    private bool _isInstalled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(CanDownloadModel), nameof(CanRemoveModel))]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand), nameof(RemoveCommand), nameof(ExplainCommand))]
    private bool _isDownloading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(CanRemoveModel))]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand), nameof(ExplainCommand))]
    private bool _isExplaining;

    [ObservableProperty] private double _percent;

    public bool IsBusy => IsDownloading || IsExplaining;
    public bool CanDownloadModel => !IsInstalled && !IsDownloading;
    public bool CanRemoveModel => (IsInstalled || _store.PartialBytes > 0 || _store.HasReplacedModel) && !IsBusy;
    public string DownloadText => Text.Format("AiDownload", Size(_store.Model.SizeBytes));

    public string State => _message?.Invoke()
        ?? (IsInstalled ? Ready() : Text.Get(_store.HasReplacedModel ? "AiOldModel" : "AiNotInstalled"));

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
        var model = _store.Model;
        if (!Confirm(Text.Format("AiDownloadConfirm",
                model.Name, Size(model.SizeBytes), model.Url.Host, model.License, _store.ModelPath)))
            return;

        IsDownloading = true;
        Percent = 0;
        var progress = new Progress<ModelDownloadProgress>(p =>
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
            await Task.Run(() => _store.DownloadAsync(progress, cancellationToken), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            result = () => Text.Get("AiDownloadCancelled");
        }
        catch (ModelVerificationException)
        {
            result = () => Text.Get("AiVerifyFailed");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            result = () => Text.Format("AiDownloadFailed", ex.Message);
        }

        IsDownloading = false;
        IsInstalled = _store.IsInstalled;
        Say(result);
    }

    [RelayCommand(CanExecute = nameof(CanRemoveModel))]
    private async Task RemoveAsync()
    {
        if (!Confirm(Text.Format("AiRemoveConfirm", _store.ModelPath)))
            return;

        Func<string>? result = null;
        try
        {
            await _explainer.UnloadAsync();
            _store.Remove();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            result = () => Text.Format("AiRemoveFailed", ex.Message);
        }

        IsInstalled = _store.IsInstalled;
        Say(result);
    }

    private bool CanExplain(FolderRowViewModel? row) => !IsBusy;

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanExplain))]
    private async Task ExplainAsync(FolderRowViewModel? row, CancellationToken cancellationToken)
    {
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
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), cancellationToken);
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

    private static bool Confirm(string question) =>
        MessageBox.Show(question, "CacheSweep", MessageBoxButton.YesNo, MessageBoxImage.Question,
            MessageBoxResult.No) == MessageBoxResult.Yes;

    private static string Size(long bytes) => SizeFormatter.Format(bytes, Text.Culture);
}
