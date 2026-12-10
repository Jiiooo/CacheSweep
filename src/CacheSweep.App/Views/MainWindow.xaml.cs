using System.Windows;
using CacheSweep.App.ViewModels;

namespace CacheSweep.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainViewModel();
    }
}
