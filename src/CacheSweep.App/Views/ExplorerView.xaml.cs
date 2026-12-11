using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CacheSweep.App.ViewModels;

namespace CacheSweep.App.Views;

public partial class ExplorerView : UserControl
{
    public ExplorerView() => InitializeComponent();

    private void OnRowMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && sender is FrameworkElement { DataContext: FolderRowViewModel row })
        {
            ((ExplorerViewModel)DataContext).EnterCommand.Execute(row);
            e.Handled = true;
        }
    }

    // Enter goes into the selected folder, Backspace goes up.
    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        var viewModel = (ExplorerViewModel)DataContext;
        if (e.Key == Key.Enter)
            viewModel.EnterCommand.Execute(viewModel.SelectedRow);
        else if (e.Key == Key.Back && viewModel.UpCommand.CanExecute(null))
            viewModel.UpCommand.Execute(null);
        else
            return;

        // Keep the keyboard in the list after its content has changed.
        FolderList.Focus();
        e.Handled = true;
    }
}
