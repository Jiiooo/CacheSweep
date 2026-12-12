using System.Windows;
using Microsoft.Win32;

namespace CacheSweep.App.Services;

/// <summary>The dialogs the view models open, behind an interface so tests can answer them without a window.</summary>
public interface IDialogService
{
    /// <summary>A Yes/No warning whose default answer is No.</summary>
    bool Confirm(string message, string title);

    /// <summary>Folders the user picked, or null if the dialog was dismissed.</summary>
    IReadOnlyList<string>? PickFolders(string title);
}

public sealed class WpfDialogService : IDialogService
{
    public bool Confirm(string message, string title) =>
        MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
        == MessageBoxResult.Yes;

    public IReadOnlyList<string>? PickFolders(string title)
    {
        var dialog = new OpenFolderDialog { Title = title, Multiselect = true };
        return dialog.ShowDialog() == true ? dialog.FolderNames : null;
    }
}
