using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using CacheSweep.App.Localization;
using CacheSweep.Core.Exploring;
using CacheSweep.Core.Knowledge;
using CacheSweep.Core.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace CacheSweep.App.ViewModels;

/// <summary>The "largest folders" tab. Read-only: the only thing it does with a folder is open it.</summary>
public sealed partial class ExplorerViewModel : ObservableObject
{
    private readonly FolderExplorer _explorer;
    private readonly PathExpander _expander;
    private readonly IReadOnlyList<KnownFolder> _knowledge = KnowledgeBase.LoadBuiltIn();
    private KnowledgeIndex? _index;

    // Kept as a function so it can be worded again in another language.
    private Func<string> _status = () => Text.Get("ExplorerReady");

    public ExplorerViewModel(FolderExplorer explorer, PathExpander expander, AiViewModel? ai = null)
    {
        Ai = ai ?? new AiViewModel();
        _explorer = explorer;
        _expander = expander;
        Drives = DriveInfo.GetDrives()
            .Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady)
            .Select(d => d.Name)
            .ToList();
        Ai.GuessesChanged += RefreshRows;
    }

    public AiViewModel Ai { get; }

    public IReadOnlyList<string> Drives { get; }
    public ObservableCollection<FolderRowViewModel> Rows { get; } = [];
    public string Status => _status();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCurrent), nameof(OwnFilesText))]
    [NotifyCanExecuteChangedFor(nameof(UpCommand))]
    private FolderRowViewModel? _current;

    [ObservableProperty] private FolderRowViewModel? _selectedRow;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand), nameof(PickCommand), nameof(UpCommand))]
    private bool _isScanning;

    public bool HasCurrent => Current is not null;

    public string? OwnFilesText => Current is null
        ? null
        : Text.Format("ExplorerOwnFiles", Size(Current.Node.OwnBytes));

    private void SetStatus(Func<string> status)
    {
        _status = status;
        OnPropertyChanged(nameof(Status));
    }

    private void RefreshRows()
    {
        Current?.Refresh();
        foreach (var row in Rows)
            row.Refresh();
    }

    public void Refresh()
    {
        Ai.Refresh();
        RefreshRows();
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(OwnFilesText));
    }

    private bool CanStart() => !IsScanning;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task PickAsync()
    {
        var dialog = new OpenFolderDialog { Title = Text.Get("ExplorerPickTitle") };
        if (dialog.ShowDialog() == true)
            await ScanCommand.ExecuteAsync(dialog.FolderName);
    }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanStart))]
    private async Task ScanAsync(string path, CancellationToken cancellationToken)
    {
        Current = null;
        Rows.Clear();
        IsScanning = true;

        var progress = new Progress<ExploreProgress>(p =>
        {
            // Reports are posted to the UI thread, so a late one can arrive after the scan has ended.
            if (IsScanning)
                SetStatus(() => Text.Format("ExplorerScanning",
                    p.Folders.ToString("N0", Text.Culture), Size(p.Bytes), p.CurrentPath));
        });

        try
        {
            var root = await _explorer.ExploreAsync(path, progress, cancellationToken);
            _index = await Task.Run(() => KnowledgeBase.Index(_knowledge, _expander), cancellationToken);
            Show(root);

            IsScanning = false;
            SetStatus(() =>
            {
                var done = Text.Format("ExplorerDone", Size(root.Bytes), root.FileCount.ToString("N0", Text.Culture));
                return root.SkippedCount == 0
                    ? done
                    : done + " " + Text.Format("ExplorerSkipped", root.SkippedCount.ToString("N0", Text.Culture));
            });
        }
        catch (OperationCanceledException)
        {
            IsScanning = false;
            SetStatus(() => Text.Get("ExplorerCancelled"));
        }
        catch (Exception ex)
        {
            IsScanning = false;
            SetStatus(() => Text.Format("ScanFailed", ex.Message));
        }
    }

    private void Show(FolderNode node)
    {
        Current = new FolderRowViewModel(node, _index?.Find(node.Path), node.Bytes, Ai);
        Rows.Clear();
        foreach (var child in node.Children)
            Rows.Add(new FolderRowViewModel(child, _index?.Find(child.Path), node.Bytes, Ai));
        SelectedRow = Rows.FirstOrDefault();
    }

    [RelayCommand]
    private void Enter(FolderRowViewModel? row)
    {
        if (row is not null && row.Node.Children.Count > 0)
            Show(row.Node);
    }

    private bool CanGoUp() => !IsScanning && Current?.Node.Parent is not null;

    [RelayCommand(CanExecute = nameof(CanGoUp))]
    private void Up()
    {
        var left = Current!.Node;
        Show(left.Parent!);
        SelectedRow = Rows.FirstOrDefault(r => r.Node == left);
    }

    [RelayCommand]
    private static void OpenFolder(FolderRowViewModel? row) => Open(row?.Path);

    /// <summary>Shows a folder in Explorer.</summary>
    internal static void Open(string? path)
    {
        if (path is null || !Directory.Exists(path))
            return;

        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        Process.Start(new ProcessStartInfo(explorer, $"\"{path}\""))?.Dispose();
    }

    private static string Size(long bytes) => SizeFormatter.Format(bytes, Text.Culture);
}
