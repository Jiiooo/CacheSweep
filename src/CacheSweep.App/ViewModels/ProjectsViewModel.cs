using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using CacheSweep.App.Localization;
using CacheSweep.Core.Cleaning;
using CacheSweep.Core.Platform;
using CacheSweep.Core.Projects;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace CacheSweep.App.ViewModels;

/// <summary>The "old projects" tab: pick folders, search, move build output to the Recycle Bin.</summary>
public sealed partial class ProjectsViewModel : ObservableObject
{
    private const int ConfirmListLimit = 12;

    private readonly ProjectFinder _finder;
    private readonly Cleaner _cleaner;

    // The age used by the last search; moving checks against the same one.
    private int _searchedDays;

    public ProjectsViewModel(ProjectFinder finder, Cleaner cleaner)
    {
        _finder = finder;
        _cleaner = cleaner;
        SetStatus(() => Text.Get("ProjectsReady"));
        UpdateSelectedTotal();
    }

    // Kept as functions so they can be worded again in another language.
    private Func<string> _status = () => "";
    private Func<string>? _summary;

    public string Status => _status();
    public string? Summary => _summary?.Invoke();

    private void SetStatus(Func<string> status)
    {
        _status = status;
        OnPropertyChanged(nameof(Status));
    }

    private void SetSummary(Func<string>? summary)
    {
        _summary = summary;
        OnPropertyChanged(nameof(Summary));
    }

    public void Refresh()
    {
        foreach (var item in Items)
            item.Refresh();
        UpdateSelectedTotal();
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(Summary));
    }

    public ObservableCollection<string> Roots { get; } = [];
    public ObservableCollection<BuildFolderViewModel> Items { get; } = [];

    [ObservableProperty] private string _minAgeDays = ProjectFinder.DefaultMinAgeDays.ToString();
    [ObservableProperty] private string _selectedTotalText = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveRootCommand))]
    private string? _selectedRoot;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(AddRootCommand), nameof(RemoveRootCommand), nameof(MoveCommand), nameof(SelectAllCommand))]
    private bool _isSearching;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(AddRootCommand), nameof(RemoveRootCommand), nameof(SearchCommand), nameof(MoveCommand), nameof(SelectAllCommand))]
    private bool _isMoving;

    public bool IsBusy => IsSearching || IsMoving;
    public bool IsIdle => !IsBusy;

    // Results found with other settings must not be moved with the new ones.
    partial void OnMinAgeDaysChanged(string value)
    {
        ClearResults();
        SearchCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void AddRoot()
    {
        var dialog = new OpenFolderDialog { Title = Text.Get("ProjectsPickTitle"), Multiselect = true };
        if (dialog.ShowDialog() != true)
            return;

        foreach (var folder in dialog.FolderNames.Where(f => !Roots.Contains(f, StringComparer.OrdinalIgnoreCase)))
            Roots.Add(folder);

        ClearResults();
        SearchCommand.NotifyCanExecuteChanged();
    }

    private bool CanRemoveRoot() => IsIdle && SelectedRoot is not null;

    [RelayCommand(CanExecute = nameof(CanRemoveRoot))]
    private void RemoveRoot()
    {
        Roots.Remove(SelectedRoot!);
        ClearResults();
        SearchCommand.NotifyCanExecuteChanged();
    }

    private bool TryDays(out int days) => int.TryParse(MinAgeDays, out days) && days is >= ProjectFinder.MinimumAgeDays and <= 36500;

    private bool CanSearch() => !IsMoving && Roots.Count > 0 && TryDays(out _);

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanSearch))]
    private async Task SearchAsync(CancellationToken cancellationToken)
    {
        if (!TryDays(out var days))
            return;

        SetSummary(null);
        ClearResults();
        IsSearching = true;

        var progress = new Progress<string>(path =>
        {
            if (IsSearching)
                SetStatus(() => Text.Format("ProjectsSearching", path));
        });

        try
        {
            var found = await _finder.FindAsync(Roots.ToList(), days, progress, cancellationToken);
            _searchedDays = days;
            foreach (var folder in found)
            {
                var item = new BuildFolderViewModel(folder);
                item.PropertyChanged += OnItemChanged;
                Items.Add(item);
            }

            IsSearching = false;
            SetStatus(() => found.Count == 0
                ? Text.Format("ProjectsNone", days)
                : Text.Format("ProjectsFound", found.Count, Size(found.Sum(f => f.Bytes))));
        }
        catch (OperationCanceledException)
        {
            IsSearching = false;
            SetStatus(() => Text.Get("ProjectsCancelled"));
        }
        catch (Exception ex)
        {
            IsSearching = false;
            SetStatus(() => Text.Format("ScanFailed", ex.Message));
        }

        UpdateSelectedTotal();
    }

    private bool CanSelectAll() => IsIdle && Items.Any(i => i.CanSelect);

    [RelayCommand(CanExecute = nameof(CanSelectAll))]
    private void SelectAll()
    {
        var select = Items.Any(i => i.CanSelect && !i.IsSelected);
        foreach (var item in Items.Where(i => i.CanSelect))
            item.IsSelected = select;
    }

    private bool CanMove() => IsIdle && Selected().Count > 0;

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanMove))]
    private async Task MoveAsync(CancellationToken cancellationToken)
    {
        var items = Selected();
        if (!Confirm(items))
            return;

        SetSummary(null);
        IsMoving = true;
        Func<string> summary;

        var progress = new Progress<CleanProgress>(p =>
        {
            if (IsMoving)
                SetStatus(() => Text.Format("ProjectsMoving", Text.Of(p.Rule.Name), p.Index + 1, p.Total));
        });

        try
        {
            var report = await _cleaner.RecycleBuildFoldersAsync(
                items.Select(i => i.Folder).ToList(), _searchedDays, progress, cancellationToken);

            summary = () => Text.Format(
                report.Cancelled ? "ProjectsSummaryCancelled" : "ProjectsSummary",
                Size(report.RemovedBytes),
                report.Rules.Count(r => r.SkippedCount == 0),
                report.Rules.Count(r => r.SkippedCount > 0));

            try
            {
                CleanLog.Write(report, CleanLog.DefaultDirectory, DateTimeOffset.Now);
                if (report.SkippedCount > 0)
                {
                    var moved = summary;
                    summary = () => moved() + Environment.NewLine + Text.Format("ProjectsSeeLog", CleanLog.DefaultDirectory);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                var described = summary;
                summary = () => described() + Environment.NewLine + Text.Format("LogFailed", ex.Message);
            }
        }
        catch (Exception ex)
        {
            summary = () => Text.Format("CleanFailed", ex.Message);
        }
        finally
        {
            IsMoving = false;
        }

        // Searching again clears the summary, so it is set afterwards.
        var search = SearchCommand.ExecuteAsync(null);
        SetSummary(summary);
        await search;
    }

    private static bool Confirm(IReadOnlyList<BuildFolderViewModel> items)
    {
        var list = string.Join(
            Environment.NewLine, items.Take(ConfirmListLimit).Select(i => $"• {i.Path} ({i.SizeText})"));
        if (items.Count > ConfirmListLimit)
            list += Environment.NewLine + Text.Format("ProjectsConfirmMore", items.Count - ConfirmListLimit);

        return MessageBox.Show(
            Text.Format("ProjectsConfirm", items.Count, Size(items.Sum(i => i.Bytes)), list),
            Text.Get("ConfirmTitle"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    [RelayCommand]
    private static void OpenFolder(BuildFolderViewModel? item)
    {
        if (item is null || !Directory.Exists(item.Path))
            return;

        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        Process.Start(new ProcessStartInfo(explorer, $"/select,\"{item.Path}\""))?.Dispose();
    }

    private void ClearResults()
    {
        Items.Clear();
        UpdateSelectedTotal();
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e) => UpdateSelectedTotal();

    private List<BuildFolderViewModel> Selected() => Items.Where(i => i.IsSelected && i.CanSelect).ToList();

    private void UpdateSelectedTotal()
    {
        SelectedTotalText = Text.Format("ProjectsSelectedTotal", Size(Selected().Sum(i => i.Bytes)));
        MoveCommand.NotifyCanExecuteChanged();
        SelectAllCommand.NotifyCanExecuteChanged();
    }

    private static string Size(long bytes) => SizeFormatter.Format(bytes, Text.Culture);
}
