using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace CacheSweep.App;

/// <summary>Light and dark theme. Follows the Windows setting until the user picks one by hand.</summary>
public static class ThemeManager
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const int UseImmersiveDarkMode = 20;

    private static bool _isDark;
    private static bool _chosenByUser;

    public static void Start()
    {
        Apply(WindowsUsesDarkTheme());
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
    }

    public static void Stop() => SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;

    public static void Toggle()
    {
        _chosenByUser = true;
        Apply(!_isDark);
    }

    public static void ApplyTitleBar(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
            return;

        // Ignored by Windows versions that have no dark title bar.
        var dark = _isDark ? 1 : 0;
        _ = DwmSetWindowAttribute(handle, UseImmersiveDarkMode, ref dark, sizeof(int));
    }

    private static void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e) =>
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (!_chosenByUser && WindowsUsesDarkTheme() != _isDark)
                Apply(!_isDark);
        });

    private static bool WindowsUsesDarkTheme()
    {
        using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
        return key?.GetValue("AppsUseLightTheme") is 0;
    }

    private static void Apply(bool dark)
    {
        _isDark = dark;
        Application.Current.Resources.MergedDictionaries[0] = new ResourceDictionary
        {
            Source = new Uri($"/CacheSweep;component/Themes/{(dark ? "Dark" : "Light")}.xaml", UriKind.Relative)
        };

        foreach (Window window in Application.Current.Windows)
            ApplyTitleBar(window);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
