using System.Windows;

namespace CacheSweep.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ThemeManager.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        ThemeManager.Stop();
        base.OnExit(e);
    }
}
