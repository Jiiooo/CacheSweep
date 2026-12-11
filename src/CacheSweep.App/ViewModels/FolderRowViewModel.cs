using CacheSweep.App.Localization;
using CacheSweep.Core.Exploring;
using CacheSweep.Core.Knowledge;
using CacheSweep.Core.Platform;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CacheSweep.App.ViewModels;

/// <summary>One folder in the explorer, with what the knowledge base says about it.</summary>
public sealed class FolderRowViewModel(FolderNode node, KnownFolder? known, long parentBytes) : ObservableObject
{
    public FolderNode Node => node;
    public string Name => node.Name;
    public string Path => node.Path;
    public string SizeText => SizeFormatter.Format(node.Bytes, Text.Culture);
    public double Percent => parentBytes > 0 ? 100.0 * node.Bytes / parentBytes : 0;

    public bool IsKnown => known is not null;
    public string? OwnerText => known is null
        ? null
        : $"{Text.Format("ExplorerOwner", known.Owner)} · {Text.Get("Hint" + known.SafeToDelete)}";
    public string? Description => known is null ? null : Text.Of(known.Description);

    /// <summary>Re-reads every text, after a language change.</summary>
    public void Refresh() => OnPropertyChanged(string.Empty);
}
