using CacheSweep.App.Localization;
using CacheSweep.Core.Cleaning;
using CacheSweep.Core.Platform;
using CacheSweep.Core.Rules;
using CacheSweep.Core.Scanning;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CacheSweep.App.ViewModels;

public sealed partial class RuleItemViewModel : ObservableObject
{
    private readonly RuleScanResult _result;

    public RuleItemViewModel(RuleScanResult result, bool isElevated, PathGuard guard)
    {
        _result = result;
        // The cleaner refuses these anyway (for example Steam under Program Files), so do not offer them.
        BlockedByGuard = IsCleanable && result.Paths.Count > 0 && result.Paths.All(guard.IsProtected);
        BlockedByAdmin = Rule.RequiresAdmin && !isElevated;
        IsSelected = Rule.Safety == Safety.Safe && CanSelect;
    }

    public CleanupRule Rule => _result.Rule;

    /// <summary>Re-reads every text, after a language change.</summary>
    public void Refresh() => OnPropertyChanged(string.Empty);

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private CategoryViewModel? _category;

    public string Name => Text.Of(Rule.Name);
    public string CategoryName => Rule.Safety switch
    {
        Safety.ReviewOnly => Text.Get("GroupReview"),
        Safety.Info => Text.Get("GroupInfo"),
        _ => Text.Of(Rule.Category)
    };
    public Safety Safety => Rule.Safety;
    public string SafetyText => Text.Get("Safety" + Rule.Safety);
    public string Description => Text.Of(Rule.Description);
    public string Consequence => Text.Of(Rule.Consequence);
    public long Bytes => _result.TotalBytes;
    public string SizeText => SizeFormatter.Format(Bytes, Text.Culture);
    public string FileCountText => Text.Format("FileCount", _result.FileCount.ToString("N0", Text.Culture));
    public string? SkippedText => _result.SkippedCount > 0 ? Text.Format("Skipped", _result.SkippedCount) : null;
    public bool BlockedByAdmin { get; }
    public bool IsCleanable => Cleaner.CanClean(Rule);
    public bool BlockedByGuard { get; }
    public bool CanSelect => IsCleanable && !BlockedByAdmin && !BlockedByGuard;
    public bool IsReviewOnly => Rule.Safety == Safety.ReviewOnly;
    public IReadOnlyList<string> Paths => _result.Paths;
    public bool HasPaths => Paths.Count > 0;

    public IReadOnlyList<string> LargestFiles => IsReviewOnly
        ? _result.LargestFiles.Select(f => $"{SizeFormatter.Format(f.Bytes, Text.Culture)}  {f.Path}").ToList()
        : [];

    public bool HasLargestFiles => IsReviewOnly && _result.LargestFiles.Count > 0;
}
