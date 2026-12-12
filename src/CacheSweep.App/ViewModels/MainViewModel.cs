using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using CacheSweep.App.Localization;
using CacheSweep.App.Services;
using CacheSweep.Core;
using CacheSweep.Core.Cleaning;
using CacheSweep.Core.Exploring;
using CacheSweep.Core.Platform;
using CacheSweep.Core.Projects;
using CacheSweep.Core.Reporting;
using CacheSweep.Core.Rules;
using CacheSweep.Core.Scanning;
using CacheSweep.Core.Updates;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CacheSweep.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    // Windows error code for "the user dismissed the UAC prompt".
    private const int ElevationCancelled = 1223;

    private readonly Scanner _scanner;
    private readonly Cleaner _cleaner;
    private readonly RuleLoadResult _rules;
    private readonly PathGuard _guard;
    private readonly List<RuleItemViewModel> _found = [];
    private readonly IDialogService _dialogs;
    private readonly string _settingsPath;
    private readonly string _logDirectory;

    public MainViewModel()
        : this(new WpfDialogService(), null, null, CleanLog.DefaultDirectory, AppSettings.DefaultPath, null,
              UpdateViewModel.Create(AppSettings.DefaultPath))
    {
    }

    /// <summary>For tests: everything that touches the real machine can be replaced.</summary>
    /// <param name="rules">Null loads the built-in rules and rules.user.json.</param>
    /// <param name="recycleBin">Null uses the real Recycle Bin.</param>
    /// <param name="modelDirectory">Where the AI model would be; null is the real folder.</param>
    /// <param name="update">Null never checks for updates.</param>
    public MainViewModel(IDialogService dialogs, RuleLoadResult? rules, IRecycleBin? recycleBin,
        string logDirectory, string settingsPath, string? modelDirectory, UpdateViewModel? update = null)
    {
        Update = update ?? new UpdateViewModel(null, new ReleaseVersion(0, 0, 0, "dev"), settingsPath);
        _dialogs = dialogs;
        _settingsPath = settingsPath;
        var fileSystem = new PhysicalFileSystem();
        var expander = new PathExpander(fileSystem);
        recycleBin ??= new WindowsRecycleBin();
        _scanner = new Scanner(fileSystem, expander, recycleBin);
        var guard = _guard = new PathGuard(ProtectedFolders.FromSystem());
        var ai = new AiViewModel(modelDirectory, dialogs);
        Explorer = new ExplorerViewModel(new FolderExplorer(fileSystem), expander, ai);
        _cleaner = new Cleaner(fileSystem, expander, recycleBin, guard);
        Projects = new ProjectsViewModel(new ProjectFinder(fileSystem, recycleBin, guard), _cleaner, dialogs, logDirectory);
        _logDirectory = logDirectory;
        _rules = rules ?? RuleLoader.Load(AppContext.BaseDirectory);

        SetStatus(() => _rules.Warnings.Count > 0
            ? Text.Format("RulesWarning", string.Join("; ", _rules.Warnings.Select(Describe)))
            : Text.Get("Ready"));

        Report = new ReportViewModel(_scanner, new FolderExplorer(fileSystem), expander, guard, _rules.Rules, Explorer.Ai,
            new FolderRemover(fileSystem, recycleBin, guard,
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)),
            () => IsCleaning || Projects!.IsMoving, dialogs, logDirectory);

        History = new HistoryViewModel(logDirectory, () => DateTimeOffset.Now, ExplorerViewModel.Open);

        RefreshDisk();
        UpdateSelectedTotal();
        Text.Changed += OnLanguageChanged;
    }

    // Status and summary are kept as functions so they can be worded again in another language.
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

    [RelayCommand]
    private void SwitchLanguage()
    {
        var language = Text.Language == AppLanguage.English ? AppLanguage.Indonesian : AppLanguage.English;
        Text.Use(language);

        try
        {
            (AppSettings.Load(_settingsPath) with { Language = language }).Save(_settingsPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus(() => Text.Format("SettingsFailed", ex.Message));
        }
    }

    private void OnLanguageChanged()
    {
        RefreshDisk();
        UpdateSelectedTotal();
        foreach (var item in _found)
            item.Refresh();
        RebuildItems();
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(Summary));
        Projects.Refresh();
        Explorer.Refresh();
        Report.Refresh();
        History.Refresh();
        Update.Refresh();
    }

    public ProjectsViewModel Projects { get; }
    public ExplorerViewModel Explorer { get; }
    public ReportViewModel Report { get; }
    public HistoryViewModel History { get; }
    public UpdateViewModel Update { get; }
    public ObservableCollection<RuleItemViewModel> Items { get; } = [];

    [ObservableProperty] private RuleItemViewModel? _selectedItem;
    [ObservableProperty] private string _selectedTotalText = "";
    [ObservableProperty] private string _diskName = "";
    [ObservableProperty] private string _diskUsageText = "";
    [ObservableProperty] private double _diskUsedPercent;
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private bool _canElevate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(CleanCommand), nameof(RestartAsAdminCommand))]
    private bool _isScanning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand), nameof(CleanCommand), nameof(RestartAsAdminCommand))]
    private bool _isCleaning;

    public bool IsBusy => IsScanning || IsCleaning;
    public bool IsIdle => !IsBusy;

    private static string Describe(RuleWarning warning) =>
        $"{RuleLoader.UserFileName}: {Text.Format("RuleWarning" + warning.Kind, warning.Detail)}";

    private bool CanScan() => !IsCleaning;

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanScan))]
    private async Task ScanAsync(CancellationToken cancellationToken)
    {
        SetSummary(null);
        CanElevate = false;
        IsScanning = true;
        ProgressPercent = 0;
        SelectedItem = null;
        _found.Clear();
        Items.Clear();
        UpdateSelectedTotal();
        RefreshDisk();

        var progress = new Progress<ScanProgress>(OnProgress);
        try
        {
            await _scanner.ScanAsync(_rules.Rules, progress, cancellationToken);
            var total = _found.Where(i => i.IsCleanable).Sum(i => i.Bytes);
            SetStatus(() => Text.Format("ScanDone", Size(total)));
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
            IsScanning = false;
        }
    }

    private void OnProgress(ScanProgress progress)
    {
        // Reports are posted to the UI thread, so a late one can arrive after the scan has ended.
        if (!IsScanning)
            return;

        ProgressPercent = 100.0 * progress.Completed / progress.Total;

        if (progress.Result is null)
        {
            SetStatus(() => Text.Format("Scanning", Text.Of(progress.Rule.Name), progress.Completed + 1, progress.Total));
            return;
        }

        if (!progress.Result.Found)
            return;

        var item = new RuleItemViewModel(progress.Result, Environment.IsPrivilegedProcess, _guard);
        item.PropertyChanged += OnItemChanged;
        _found.Add(item);
        CanElevate |= item.BlockedByAdmin;
        RebuildItems();
        UpdateSelectedTotal();
    }

    // Groups and the items within them are both ordered from largest to smallest.
    private void RebuildItems()
    {
        var selected = SelectedItem;
        Items.Clear();

        foreach (var group in _found.GroupBy(i => i.CategoryName).OrderByDescending(g => g.Sum(i => i.Bytes)))
        {
            var category = new CategoryViewModel(group.Key, SizeFormatter.Format(group.Sum(i => i.Bytes), Text.Culture));
            foreach (var item in group.OrderByDescending(i => i.Bytes))
            {
                item.Category = category;
                Items.Add(item);
            }
        }

        SelectedItem = selected;
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RuleItemViewModel.IsSelected))
            UpdateSelectedTotal();
    }

    private void UpdateSelectedTotal()
    {
        SelectedTotalText = Text.Format("SelectedTotal", Size(Selected().Sum(i => i.Bytes)));
        CleanCommand.NotifyCanExecuteChanged();
    }

    private List<RuleItemViewModel> Selected() => _found.Where(i => i.IsSelected && i.CanSelect).ToList();

    private static string Size(long bytes) => SizeFormatter.Format(bytes, Text.Culture);

    private static long SystemDriveFreeSpace() =>
        new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!).TotalFreeSpace;

    private bool CanStartCleaning() => IsIdle && Selected().Count > 0;

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanStartCleaning))]
    private async Task CleanAsync(CancellationToken cancellationToken)
    {
        var items = Selected();
        if (!Confirm(items))
            return;

        SetSummary(null);
        ProgressPercent = 0;
        IsCleaning = true;
        Func<string> summary;

        var expectedBytes = items.Sum(i => i.Bytes);
        var progress = new Progress<CleanProgress>(p =>
        {
            if (!IsCleaning)
                return;

            ProgressPercent = expectedBytes > 0
                ? Math.Min(100, 100.0 * p.RemovedBytes / expectedBytes)
                : 100.0 * p.Index / p.Total;
            SetStatus(() => Text.Format("Cleaning", Text.Of(p.Rule.Name), p.Index + 1, p.Total, Size(p.RemovedBytes)));
        });

        try
        {
            var freeBefore = SystemDriveFreeSpace();
            var report = await _cleaner.CleanAsync(items.Select(i => i.Rule).ToList(), progress, cancellationToken);
            var freeAfter = SystemDriveFreeSpace();
            summary = () => Describe(report, freeBefore, freeAfter);

            try
            {
                CleanLog.Write(report, _logDirectory, DateTimeOffset.Now);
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
            IsCleaning = false;
        }

        // Fresh numbers for what is left. Starting a scan clears the summary, so it is set afterwards.
        var rescan = ScanCommand.ExecuteAsync(null);
        SetSummary(summary);
        await rescan;
    }

    private bool Confirm(IReadOnlyList<RuleItemViewModel> items)
    {
        var list = string.Join(Environment.NewLine, items.Select(i => $"• {i.Name} ({i.SizeText})"));
        var message = Text.Format("ConfirmClean", Size(items.Sum(i => i.Bytes)), list);

        if (items.Any(i => i.Rule.Action == CleanAction.EmptyRecycleBin))
            message += Environment.NewLine + Environment.NewLine + Text.Get("ConfirmRecycleBin");

        return _dialogs.Confirm(message, Text.Get("ConfirmTitle"));
    }

    private static string Describe(CleanReport report, long freeBefore, long freeAfter)
    {
        var text = Text.Format(
            report.Cancelled ? "SummaryCancelled" : "Summary",
            Size(report.RemovedBytes),
            report.SkippedCount.ToString("N0", Text.Culture));

        return text + Environment.NewLine + Text.Format("SummaryFreeSpace", Size(freeBefore), Size(freeAfter));
    }

    private bool CanRestartAsAdmin() => IsIdle;

    [RelayCommand(CanExecute = nameof(CanRestartAsAdmin))]
    private void RestartAsAdmin()
    {
        try
        {
            // Windows shows its own UAC prompt; no password ever passes through this app.
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" })
                ?.Dispose();
            Application.Current.Shutdown();
        }
        catch (Win32Exception ex)
        {
            SetStatus(() => ex.NativeErrorCode == ElevationCancelled
                ? Text.Get("ElevationCancelled")
                : Text.Format("ElevationFailed", ex.Message));
        }
    }

    private void RefreshDisk()
    {
        var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
        var used = drive.TotalSize - drive.TotalFreeSpace;

        DiskName = Text.Format("Disk", drive.Name.TrimEnd('\\'));
        DiskUsedPercent = 100.0 * used / drive.TotalSize;
        DiskUsageText = Text.Format(
            "DiskUsage",
            SizeFormatter.Format(used, Text.Culture),
            SizeFormatter.Format(drive.TotalSize, Text.Culture),
            SizeFormatter.Format(drive.TotalFreeSpace, Text.Culture));
    }

    [RelayCommand]
    private void OpenFolder(RuleItemViewModel? item)
    {
        var path = item?.Paths.FirstOrDefault();
        if (path is null)
            return;

        // Files are highlighted in their folder rather than opened.
        var arguments = Directory.Exists(path) ? $"\"{path}\"" : $"/select,\"{path}\"";
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        Process.Start(new ProcessStartInfo(explorer, arguments))?.Dispose();
    }
}
