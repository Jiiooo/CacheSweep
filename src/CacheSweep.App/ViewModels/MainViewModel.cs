using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using CacheSweep.App.Localization;
using CacheSweep.Core.Platform;
using CacheSweep.Core.Rules;
using CacheSweep.Core.Scanning;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CacheSweep.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly Scanner _scanner;
    private readonly RuleLoadResult _rules;
    private readonly List<RuleItemViewModel> _found = [];

    public MainViewModel()
    {
        var fileSystem = new PhysicalFileSystem();
        _scanner = new Scanner(fileSystem, new PathExpander(fileSystem), new WindowsRecycleBin());
        _rules = RuleLoader.Load(AppContext.BaseDirectory);

        Status = _rules.Warnings.Count > 0
            ? Text.Format("RulesWarning", string.Join("; ", _rules.Warnings))
            : Text.Get("Ready");

        RefreshDisk();
        UpdateSelectedTotal();
    }

    public ObservableCollection<RuleItemViewModel> Items { get; } = [];

    [ObservableProperty] private RuleItemViewModel? _selectedItem;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _selectedTotalText = "";
    [ObservableProperty] private string _diskName = "";
    [ObservableProperty] private string _diskUsageText = "";
    [ObservableProperty] private double _diskUsedPercent;
    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private double _progressPercent;

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task ScanAsync(CancellationToken cancellationToken)
    {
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
            Status = Text.Format("ScanDone", SizeFormatter.Format(total, Text.Culture));
        }
        catch (OperationCanceledException)
        {
            Status = Text.Get("ScanCancelled");
        }
        catch (Exception ex)
        {
            Status = Text.Format("ScanFailed", ex.Message);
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
            Status = Text.Format("Scanning", progress.Rule.Name, progress.Completed + 1, progress.Total);
            return;
        }

        if (!progress.Result.Found)
            return;

        var item = new RuleItemViewModel(progress.Result, Environment.IsPrivilegedProcess);
        item.PropertyChanged += OnItemChanged;
        _found.Add(item);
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

    private void UpdateSelectedTotal() => SelectedTotalText = Text.Format(
        "SelectedTotal",
        SizeFormatter.Format(_found.Where(i => i.IsSelected).Sum(i => i.Bytes), Text.Culture));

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
