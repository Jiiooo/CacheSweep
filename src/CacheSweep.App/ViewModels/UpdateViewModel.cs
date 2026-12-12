using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using CacheSweep.App.Localization;
using CacheSweep.Core;
using CacheSweep.Core.Updates;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CacheSweep.App.ViewModels;

/// <summary>
/// The "a newer version exists" banner. It only ever offers to open the release page in the browser; the app
/// never downloads or installs an update.
/// </summary>
public sealed partial class UpdateViewModel : ObservableObject
{
    private readonly UpdateChecker? _checker;
    private readonly ReleaseVersion _current;
    private readonly string _settingsPath;
    private readonly Action<Uri> _open;
    private readonly bool _force;

    /// <param name="checker">Null means no check is ever made, which is what tests use.</param>
    /// <param name="force">Debug only: ignore the setting and the daily limit, and write nothing.</param>
    public UpdateViewModel(UpdateChecker? checker, ReleaseVersion current, string settingsPath,
        Action<Uri>? open = null, bool force = false)
    {
        _checker = checker;
        _current = current;
        _settingsPath = settingsPath;
        _open = open ?? OpenInBrowser;
        _force = force;
        _checkEnabled = AppSettings.Load(settingsPath).UpdateCheck;
    }

    /// <summary>The real thing: this assembly's version, GitHub, and the real settings file.</summary>
    public static UpdateViewModel Create(string settingsPath)
    {
        var current = ReleaseVersion.Parse(
            typeof(UpdateViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion)
            ?? new ReleaseVersion(0, 0, 0, "dev");

#if DEBUG
        // Debug builds can pretend GitHub answered with a newer release, without any network:
        // set CACHESWEEP_FAKE_RELEASE to a tag such as v9.9.9.
        if (Environment.GetEnvironmentVariable("CACHESWEEP_FAKE_RELEASE") is { Length: > 0 } fake)
        {
            var body = $$"""{"tag_name":"{{fake}}"}""";
            var handler = new FakeGitHub(body);
            return new UpdateViewModel(
                new UpdateChecker(new HttpClient(handler), settingsPath, current, () => DateTimeOffset.UtcNow),
                current, settingsPath, force: true);
        }
#endif
        return new UpdateViewModel(
            new UpdateChecker(new HttpClient(), settingsPath, current, () => DateTimeOffset.UtcNow), current, settingsPath);
    }

#if DEBUG
    private sealed class FakeGitHub(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
    }
#endif

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVisible), nameof(Message))]
    private UpdateInfo? _available;

    [ObservableProperty] private bool _checkEnabled;

    public bool IsVisible => Available is not null;

    public string Message => Available is null
        ? ""
        : Text.Format("UpdateAvailable", Available.Version.ToString(), _current.ToString());

    /// <summary>Asks the checker, on a background thread, and shows the banner if there is something newer.</summary>
    public async Task CheckAsync()
    {
        if (_checker is null)
            return;

        // Failures are silent inside the checker; the banner just stays hidden.
        var result = await Task.Run(() => _checker.CheckAsync(force: _force)).ConfigureAwait(true);
        Available = result;
    }

    partial void OnCheckEnabledChanged(bool value)
    {
        try
        {
            (AppSettings.Load(_settingsPath) with { UpdateCheck = value }).Save(_settingsPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The choice still holds for this run.
        }
    }

    [RelayCommand]
    private void OpenRelease()
    {
        if (Available is { } update)
            _open(update.Page);
    }

    [RelayCommand]
    private void Dismiss()
    {
        if (Available is { } update)
            _checker?.Dismiss(update);
        Available = null;
    }

    public void Refresh() => OnPropertyChanged(string.Empty);

    private static void OpenInBrowser(Uri page) =>
        Process.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true })?.Dispose();
}
