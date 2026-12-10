using System.Globalization;
using System.Windows;
using CacheSweep.App.Localization;
using CacheSweep.Core;

namespace CacheSweep.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Chosen before the main window is created.
        Text.Use(AppLanguage.Resolve(AppSettings.Load(AppSettings.DefaultPath).Language, CultureInfo.CurrentUICulture));
        base.OnStartup(e);
        ThemeManager.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        ThemeManager.Stop();
        base.OnExit(e);
    }
}
