using System.Windows;
using System.Windows.Controls;
using CacheSweep.App.ViewModels;

namespace CacheSweep.App.Views;

public partial class HistoryView : UserControl
{
    public HistoryView() => InitializeComponent();

    // The log may have grown since the tab was last shown.
    private void OnLoaded(object sender, RoutedEventArgs e) => (DataContext as HistoryViewModel)?.Refresh();
}
