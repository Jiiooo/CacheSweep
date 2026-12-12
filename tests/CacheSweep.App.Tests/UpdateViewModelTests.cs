using System.Net.Http;
using System.Net;
using CacheSweep.App.ViewModels;
using CacheSweep.Core;
using CacheSweep.Core.Updates;

namespace CacheSweep.App.Tests;

public sealed class UpdateViewModelTests : LanguageTest
{
    private readonly Sandbox _box = new();

    public override void Dispose()
    {
        base.Dispose();
        _box.Dispose();
    }

    private sealed class Handler(string body) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    private UpdateViewModel Make(Handler handler, List<Uri> opened)
    {
        var current = ReleaseVersion.Parse("1.6.0")!;
        var settings = _box.PathOf("settings.json");
        return new UpdateViewModel(
            new UpdateChecker(new HttpClient(handler), settings, current, () => DateTimeOffset.UtcNow),
            current, settings, opened.Add);
    }

    [Fact]
    public void A_newer_release_shows_a_banner_that_only_opens_the_release_page()
    {
        var opened = new List<Uri>();
        var update = Make(new Handler("""{"tag_name":"v1.7.0"}"""), opened);

        PumpContext.Run(update.CheckAsync);
        update.OpenReleaseCommand.Execute(null);

        Assert.True(update.IsVisible);
        Assert.Contains("1.7.0", update.Message);
        Assert.Equal("https://github.com/Jiiooo/CacheSweep/releases/tag/v1.7.0", Assert.Single(opened).AbsoluteUri);
    }

    [Fact]
    public void Dismissing_hides_the_banner_and_no_release_means_no_banner()
    {
        var update = Make(new Handler("""{"tag_name":"v1.7.0"}"""), []);
        PumpContext.Run(update.CheckAsync);
        update.DismissCommand.Execute(null);
        Assert.False(update.IsVisible);

        var none = Make(new Handler("""{"tag_name":"v1.6.0"}"""), []);
        PumpContext.Run(none.CheckAsync);
        Assert.False(none.IsVisible);
    }

    [Fact]
    public void Turning_the_check_off_is_saved_and_stops_requests()
    {
        var handler = new Handler("""{"tag_name":"v1.7.0"}""");
        var update = Make(handler, []);

        update.CheckEnabled = false;
        PumpContext.Run(update.CheckAsync);

        Assert.False(AppSettings.Load(_box.PathOf("settings.json")).UpdateCheck);
        Assert.Equal(0, handler.Calls);
        Assert.False(update.IsVisible);
    }

    [Fact]
    public void Without_a_checker_nothing_happens()
    {
        var update = new UpdateViewModel(null, new ReleaseVersion(0, 0, 0, "dev"), _box.PathOf("settings.json"));

        PumpContext.Run(update.CheckAsync);

        Assert.False(update.IsVisible);
    }
}
