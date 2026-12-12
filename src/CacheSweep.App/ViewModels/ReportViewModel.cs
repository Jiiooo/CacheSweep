using System.Collections.ObjectModel;
using System.IO;
using CacheSweep.App.Localization;
using CacheSweep.App.Services;
using CacheSweep.Core.Cleaning;
using CacheSweep.Core.Exploring;
using CacheSweep.Core.Knowledge;
using CacheSweep.Core.Platform;
using CacheSweep.Core.Reporting;
using CacheSweep.Core.Rules;
using CacheSweep.Core.Scanning;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CacheSweep.App.ViewModels;

/// <summary>One line of a report section.</summary>
public sealed record ReportLine(string Name, string SizeText, string Detail, string? Path)
{
    /// <summary>What screen readers say for the list item.</summary>
    public override string ToString() => $"{Name}, {SizeText}";
}

/// <summary>
/// One button that scans and sorts the result into three lists. Read-only: advice to clean comes from
/// the rules and the knowledge base only, and the AI merely describes folders neither of them knows.
/// </summary>
public sealed partial class ReportViewModel : ObservableObject
{
    private readonly Scanner _scanner;
    private readonly FolderExplorer _explorer;
    private readonly PathExpander _expander;
    private readonly PathGuard _guard;
    private readonly IReadOnlyList<CleanupRule> _rules;
    private readonly FolderRemover _remover;
    private readonly Func<bool> _otherRemovalRunning;
    private readonly IDialogService _dialogs;
    private readonly string _logDirectory;
    private readonly string _profile;
    private readonly long _minBytes;

    // The data of the last report, so it can be worded again in another language.
    private List<RuleItemViewModel> _items = [];
    private IReadOnlyList<KnownReportFolder> _known = [];

    private Func<string> _status = () => Text.Get("ReportReady");

    public ReportViewModel(Scanner scanner, FolderExplorer explorer, PathExpander expander, PathGuard guard,
        IReadOnlyList<CleanupRule> rules, AiViewModel ai, FolderRemover remover, Func<bool> otherRemovalRunning,
        IDialogService dialogs, string logDirectory, string? userProfile = null,
        long minBytes = ReportFolders.DefaultMinBytes)
    {
        _dialogs = dialogs;
        _logDirectory = logDirectory;
        _profile = userProfile ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _minBytes = minBytes;
        _remover = remover;
        _otherRemovalRunning = otherRemovalRunning;
        _scanner = scanner;
        _explorer = explorer;
        _expander = expander;
        _guard = guard;
        _rules = rules;
        Ai = ai;
        Ai.GuessesChanged += RefreshUnknown;
    }

    public AiViewModel Ai { get; }
    public ObservableCollection<ReportLine> Suggested { get; } = [];
    public ObservableCollection<ReportLine> Consider { get; } = [];
    public ObservableCollection<FolderRowViewModel> Unknown { get; } = [];

    public string Status => _status();
    public string SuggestedTitle => Text.Format("ReportSuggested",
        Size(_items.Where(IsSuggested).Sum(i => i.Bytes)));

    [ObservableProperty] private bool _hasReport;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand), nameof(MoveCommand))]
    private bool _isRunning;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand), nameof(MoveCommand))]
    private bool _isMoving;

    private void SetStatus(Func<string> status)
    {
        _status = status;
        OnPropertyChanged(nameof(Status));
    }

    public void Refresh()
    {
        foreach (var item in _items)
            item.Refresh();
        Fill();
        RefreshUnknown();
        OnPropertyChanged(nameof(Status));
    }

    private void RefreshUnknown()
    {
        foreach (var row in Unknown)
            row.Refresh();
    }

    private bool CanCreate() => !IsRunning && !IsMoving;

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanCreate))]
    private async Task CreateAsync(CancellationToken cancellationToken)
    {
        IsRunning = true;
        HasReport = false;
        _items = [];
        _known = [];
        Unknown.Clear();
        Fill();

        try
        {
            var scanning = true;
            var results = await _scanner.ScanAsync(_rules, new Progress<ScanProgress>(p =>
            {
                if (scanning)
                    SetStatus(() => Text.Format("Scanning", Text.Of(p.Rule.Name),
                        Math.Min(p.Completed + 1, p.Total), p.Total));
            }), cancellationToken);
            scanning = false;

            var exploring = true;
            var root = await _explorer.ExploreAsync(_profile, new Progress<ExploreProgress>(p =>
            {
                if (exploring)
                    SetStatus(() => Text.Format("ExplorerScanning",
                        p.Folders.ToString("N0", Text.Culture), Size(p.Bytes), p.CurrentPath));
            }), cancellationToken);
            exploring = false;

            var index = await Task.Run(() => KnowledgeBase.Index(KnowledgeBase.LoadBuiltIn(), _expander),
                cancellationToken);
            var folders = ReportFolders.Pick(root, index, results.SelectMany(r => r.Paths), _minBytes);

            _items = results.Where(r => r.Found && r.TotalBytes > 0)
                .Select(r => new RuleItemViewModel(r, Environment.IsPrivilegedProcess, _guard))
                .ToList();
            _known = folders.Known;
            foreach (var folder in folders.Unknown)
                Unknown.Add(new FolderRowViewModel(folder, null, root.Bytes, Ai)
                {
                    Block = _remover.CheckPath(folder.Path)
                });
            Fill();
            HasReport = true;

            await GuessAsync(cancellationToken);
            SetStatus(() => Text.Get(Ai.IsInstalled ? "ReportDone" : "ReportDoneNoAi"));
        }
        catch (OperationCanceledException)
        {
            SetStatus(() => Text.Get("ScanCancelled"));
        }
        catch (Exception ex)
        {
            SetStatus(() => Text.Format("ScanFailed", ex.Message));
        }
        finally
        {
            IsRunning = false;
        }
    }

    // Never downloads the model: without it the folders are listed without a guess.
    private async Task GuessAsync(CancellationToken cancellationToken)
    {
        if (!Ai.IsInstalled)
            return;

        using var stop = cancellationToken.Register(() => Ai.ExplainCancelCommand.Execute(null));
        for (var i = 0; i < Unknown.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var number = i + 1;
            SetStatus(() => Text.Format("ReportGuessing", number, Unknown.Count));
            if (Unknown[i].AiText is null && Ai.ExplainCommand.CanExecute(Unknown[i]))
                await Ai.ExplainCommand.ExecuteAsync(Unknown[i]);
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    private static bool IsSuggested(RuleItemViewModel item) => item.Safety == Safety.Safe && item.CanSelect;

    private void Fill()
    {
        Suggested.Clear();
        foreach (var item in _items.Where(IsSuggested).OrderByDescending(i => i.Bytes))
            Suggested.Add(Line(item));

        var consider = _items
            .Where(i => i.Safety != Safety.Info && !IsSuggested(i))
            .Select(i => (i.Bytes, Line: Line(i)))
            .Concat(_known.Select(k => (k.Folder.Bytes, Line: new ReportLine(
                k.Folder.Path,
                Size(k.Folder.Bytes),
                $"{Text.Format("ExplorerOwner", k.Known.Owner)} · {Text.Get("Hint" + k.Known.SafeToDelete)}. "
                + Text.Of(k.Known.Description),
                k.Folder.Path))));

        Consider.Clear();
        foreach (var entry in consider.OrderByDescending(e => e.Bytes))
            Consider.Add(entry.Line);
        OnPropertyChanged(nameof(SuggestedTitle));
    }

    private static ReportLine Line(RuleItemViewModel item)
    {
        var detail = $"{item.SafetyText}. {item.Consequence}";
        if (item.BlockedByAdmin)
            detail += " " + Text.Get("NeedsAdmin");
        if (item.BlockedByGuard)
            detail += " " + Text.Get("InProtectedFolder");

        return new ReportLine(item.Name, item.SizeText, detail,
            item.Paths.FirstOrDefault(Directory.Exists));
    }

    private bool CanMove(FolderRowViewModel? row) => !IsRunning && !IsMoving && row is { CanMove: true };

    // Only ever started by the button on a row: never by the scan or by what the AI said.
    [RelayCommand(CanExecute = nameof(CanMove))]
    private async Task MoveAsync(FolderRowViewModel row)
    {
        if (_otherRemovalRunning())
        {
            SetStatus(() => Text.Get("RemoveBusy"));
            return;
        }

        IsMoving = true;
        try
        {
            SetStatus(() => Text.Format("RemoveChecking", row.Path));
            var check = await Task.Run(() => _remover.Check(row.Path));
            if (check.Block != FolderBlock.None)
            {
                SetStatus(() => $"{row.Path}: {Text.Get("Remove" + check.Block)}");
                return;
            }

            var question = Text.Format("RemoveConfirm",
                row.Path, Size(check.Bytes), check.FileCount.ToString("N0", Text.Culture));
            if (!_dialogs.Confirm(question, "CacheSweep"))
            {
                SetStatus(() => Text.Get("ReportDone"));
                return;
            }

            var moved = await Task.Run(() => _remover.Move(row.Path));
            if (moved)
                Unknown.Remove(row);
            SetStatus(() => Text.Format(moved ? "RemoveDone" : "RemoveFailed", row.Path));
            CleanLog.WriteMove(row.Path, check.FileCount, check.Bytes, moved, _logDirectory,
                DateTimeOffset.Now);
        }
        catch (Exception ex)
        {
            SetStatus(() => Text.Format("CleanFailed", ex.Message));
        }
        finally
        {
            IsMoving = false;
        }
    }

    [RelayCommand]
    private static void OpenFolder(string? path) => ExplorerViewModel.Open(path);

    private static string Size(long bytes) => SizeFormatter.Format(bytes, Text.Culture);
}
