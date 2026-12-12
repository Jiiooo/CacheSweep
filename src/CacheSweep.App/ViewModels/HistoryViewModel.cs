using System.Collections.ObjectModel;
using CacheSweep.App.Localization;
using CacheSweep.Core.Cleaning;
using CacheSweep.Core.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CacheSweep.App.ViewModels;

/// <summary>One row of the history table, worded in the current language.</summary>
public sealed class HistoryRow(HistoryEntry entry)
{
    public string Date => entry.Time.ToLocalTime().ToString("g", Text.Culture);
    public string Action => Text.Get(entry.Kind switch
    {
        HistoryKind.OldProject => "HistoryKindOldProject",
        HistoryKind.MoveToRecycleBin => "HistoryKindMove",
        _ => "HistoryKindClean",
    });
    public string Target => entry.Target;
    public string Files => entry.Files.ToString("N0", Text.Culture);
    public string Freed => SizeFormatter.Format(entry.FreedBytes, Text.Culture);
    public string Result => Text.Get(entry.Success ? "HistoryOk" : "HistoryFailed");
    public bool Success => entry.Success;

    public override string ToString() => $"{Date}, {Action}, {Target}, {Freed}, {Result}";
}

/// <summary>The "history" tab: a read-only table built from the cleanup logs.</summary>
public sealed partial class HistoryViewModel(string logDirectory, Func<DateTimeOffset> now, Action<string> openFolder)
    : ObservableObject
{
    private IReadOnlyList<HistoryEntry> _entries = [];

    public ObservableCollection<HistoryRow> Rows { get; } = [];

    [ObservableProperty] private string _monthText = "";
    [ObservableProperty] private string _allText = "";
    [ObservableProperty] private bool _isEmpty = true;

    /// <summary>Reads the logs again, and words the table again (also after a language change).</summary>
    [RelayCommand]
    public void Refresh()
    {
        _entries = CleanHistory.Read(logDirectory);
        var totals = CleanHistory.Totals(_entries, now());

        Rows.Clear();
        foreach (var entry in _entries)
            Rows.Add(new HistoryRow(entry));

        IsEmpty = _entries.Count == 0;
        MonthText = Text.Format("HistoryMonth", SizeFormatter.Format(totals.ThisMonthBytes, Text.Culture));
        AllText = Text.Format("HistoryAll", SizeFormatter.Format(totals.AllTimeBytes, Text.Culture),
            _entries.Count.ToString("N0", Text.Culture));
    }

    [RelayCommand]
    private void OpenLogs() => openFolder(logDirectory);
}
