using CacheSweep.App.Localization;
using CacheSweep.Core.Exploring;
using CacheSweep.Core.Knowledge;
using CacheSweep.Core.Platform;
using CacheSweep.Core.Reporting;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CacheSweep.App.ViewModels;

/// <summary>One folder in the explorer, with what the knowledge base says about it.</summary>
public sealed class FolderRowViewModel(FolderNode node, KnownFolder? known, long parentBytes, AiViewModel ai)
    : ObservableObject
{
    public FolderNode Node => node;
    public string Name => node.Name;
    public string Path => node.Path;
    public string SizeText => SizeFormatter.Format(node.Bytes, Text.Culture);
    public double Percent => parentBytes > 0 ? 100.0 * node.Bytes / parentBytes : 0;

    public KnownFolder? Known => known;

    /// <summary>Set by the report, the only place that can move a folder.</summary>
    public FolderBlock Block { get; init; }
    public bool CanMove => Block == FolderBlock.None;
    public string? BlockText => CanMove ? null : Text.Get("Remove" + Block);
    public bool IsKnown => known is not null;
    public bool CanAskAi => known is null;

    /// <summary>Shown apart from the knowledge base, always with a warning that it is a guess.</summary>
    public string? AiText => known is null ? ai.GuessFor(node.Path) : null;
    public bool AiCached => known is null && ai.IsCached(node.Path);
    public System.Windows.Input.ICommand AskAgainCommand => ai.AskAgainCommand;
    public string? OwnerText => known is null
        ? null
        : $"{Text.Format("ExplorerOwner", known.Owner)} · {Text.Get("Hint" + known.SafeToDelete)}";
    public string? Description => known is null ? null : Text.Of(known.Description);

    /// <summary>Re-reads every text, after a language change.</summary>
    public void Refresh() => OnPropertyChanged(string.Empty);
}
