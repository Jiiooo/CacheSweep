using System.IO;
using CacheSweep.App.Localization;
using CacheSweep.Core.Platform;
using CacheSweep.Core.Projects;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CacheSweep.App.ViewModels;

public sealed partial class BuildFolderViewModel(BuildFolder folder) : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public BuildFolder Folder => folder;

    /// <summary>Re-reads every text, after a language change.</summary>
    public void Refresh() => OnPropertyChanged(string.Empty);
    public string Path => folder.Path;
    public long Bytes => folder.Bytes;
    public string SizeText => SizeFormatter.Format(folder.Bytes, Text.Culture);
    public bool CanSelect => folder.Block == BuildFolderBlock.None;

    public string Details
    {
        get
        {
            var name = System.IO.Path.GetFileName(folder.Project);
            var files = folder.FileCount.ToString("N0", Text.Culture);
            var age = folder.LastModifiedUtc == DateTime.MinValue
                ? Text.Get("ProjectNeverModified")
                : folder.LastModifiedUtc.ToLocalTime().ToString("d MMM yyyy", Text.Culture);

            return Text.Format("ProjectDetails", name, age, files);
        }
    }

    public string? BlockText => CanSelect ? null : Text.Get("Block" + folder.Block);
}
