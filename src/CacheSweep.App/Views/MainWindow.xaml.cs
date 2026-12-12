using System.ComponentModel;
using System.Windows;
using CacheSweep.App.ViewModels;

namespace CacheSweep.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainViewModel();
        // The check starts after the window is on screen, and runs on a background thread.
        ContentRendered += async (_, _) => await ((MainViewModel)DataContext).Update.CheckAsync();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
    }

    private void OnToggleTheme(object sender, RoutedEventArgs e) => ThemeManager.Toggle();

    // Closing in the middle of a cleanup first cancels it, so the log still gets written.
    protected override void OnClosing(CancelEventArgs e)
    {
        if (DataContext is MainViewModel { IsCleaning: true } viewModel)
        {
            viewModel.CleanCancelCommand.Execute(null);
            e.Cancel = true;
        }
        else if (DataContext is MainViewModel { Projects.IsMoving: true } main)
        {
            main.Projects.MoveCancelCommand.Execute(null);
            e.Cancel = true;
        }

        base.OnClosing(e);
    }
}
