using System.Net;
using CacheSweep.Core;
using CacheSweep.Core.Updates;

namespace CacheSweep.Core.Tests;

public sealed class UpdateTests : IDisposable
{
    private readonly Sandbox _box = new();
    private readonly FakeGitHub _github = new();
    private DateTimeOffset _now = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

    public void Dispose() => _box.Dispose();

    private string Settings => _box.PathOf("settings.json");

    private UpdateChecker Checker(string running = "1.6.0") =>
        new(new HttpClient(_github), Settings, ReleaseVersion.Parse(running)!, () => _now);

    [Theory]
    [InlineData("v1.6.0", "1.6.0", false)]
    [InlineData("1.6.0+abc123", "1.6.0", false)]
    [InlineData("v1.7", "1.7.0", false)]
    [InlineData("v1.7.0-rc.1", "1.7.0-rc.1", true)]
    public void Tags_are_read_as_versions(string tag, string expected, bool prerelease)
    {
        var version = ReleaseVersion.Parse(tag);

        Assert.NotNull(version);
        Assert.Equal(expected, version.ToString());
        Assert.Equal(prerelease, version.IsPrerelease);
    }

    [Theory]
    [InlineData("runtime-0.30.0")]
    [InlineData("latest")]
    [InlineData("v")]
    [InlineData("vX.Y.Z")]
    [InlineData("1.2.3.4")]
    [InlineData("v1.2.3;rm -rf")]
    [InlineData("v99999999999.0.0")]
    [InlineData("")]
    [InlineData(null)]
    public void Other_tags_are_not_versions(string? tag) => Assert.Null(ReleaseVersion.Parse(tag));

    [Theory]
    [InlineData("1.7.0", "1.6.0", 1)]
    [InlineData("1.6.0", "1.6.0", 0)]
    [InlineData("1.10.0", "1.9.0", 1)]
    [InlineData("1.6.1", "1.7.0", -1)]
    [InlineData("1.7.0-rc.1", "1.7.0", -1)]
    [InlineData("1.7.0", "1.7.0-rc.1", 1)]
    [InlineData("1.7.0-rc.2", "1.7.0-rc.10", -1)]
    [InlineData("1.7.0-alpha", "1.7.0-beta", -1)]
    [InlineData("1.7.0-rc", "1.7.0-rc.1", -1)]
    public void Versions_are_ordered_like_semantic_versions(string left, string right, int expected) =>
        Assert.Equal(expected, ReleaseVersion.Parse(left)!.CompareTo(ReleaseVersion.Parse(right)));

    [Fact]
    public async Task A_newer_release_is_offered_with_its_own_release_page()
    {
        _github.Respond("""{"tag_name":"v1.7.0","html_url":"https://evil.example/x"}""");

        var update = await Checker().CheckAsync();

        Assert.NotNull(update);
        Assert.Equal("v1.7.0", update.Tag);
        Assert.Equal("https://github.com/Jiiooo/CacheSweep/releases/tag/v1.7.0", update.Page.AbsoluteUri);
    }

    [Fact]
    public async Task The_request_is_a_plain_GET_with_only_a_generic_user_agent()
    {
        _github.Respond("""{"tag_name":"v1.6.0"}""");

        await Checker("1.6.0").CheckAsync();

        var request = Assert.Single(_github.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal(UpdateChecker.LatestReleaseUrl, request.Uri);
        Assert.Equal("CacheSweep/1.6.0", request.UserAgent);
        Assert.Null(request.Body);
        Assert.False(request.HasCookiesOrAuthorization);
    }

    [Theory]
    [InlineData("v1.6.0")]
    [InlineData("v1.5.0")]
    [InlineData("runtime-0.30.0")]
    [InlineData("v1.7.0-rc.1")]
    [InlineData("nonsense")]
    public async Task Nothing_is_offered_for_the_same_older_runtime_prerelease_or_garbage_tag(string tag)
    {
        _github.Respond($$"""{"tag_name":"{{tag}}"}""");

        Assert.Null(await Checker().CheckAsync());
    }

    [Fact]
    public async Task A_running_prerelease_is_older_than_its_release()
    {
        _github.Respond("""{"tag_name":"v1.7.0"}""");

        Assert.NotNull(await Checker("1.7.0-rc.1").CheckAsync());
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"tag_name":42}""")]
    [InlineData("""{"message":"API rate limit exceeded"}""")]
    [InlineData("")]
    public async Task Bad_JSON_is_silent(string body)
    {
        _github.Respond(body);

        Assert.Null(await Checker().CheckAsync());
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task A_rate_limit_or_server_error_is_silent(HttpStatusCode status)
    {
        _github.Respond("""{"tag_name":"v9.0.0"}""", status);

        Assert.Null(await Checker().CheckAsync());
    }

    [Fact]
    public async Task Being_offline_is_silent()
    {
        _github.Throw(new HttpRequestException("no network"));

        Assert.Null(await Checker().CheckAsync());
    }

    [Fact]
    public async Task A_timeout_is_silent()
    {
        _github.Throw(new TaskCanceledException());

        Assert.Null(await Checker().CheckAsync());
    }

    [Fact]
    public async Task It_asks_at_most_once_a_day_but_keeps_offering_what_it_learned()
    {
        _github.Respond("""{"tag_name":"v1.7.0"}""");
        var checker = Checker();

        Assert.NotNull(await checker.CheckAsync());
        _now = _now.AddHours(23);
        Assert.NotNull(await checker.CheckAsync());
        Assert.Single(_github.Requests);

        _now = _now.AddHours(2);
        Assert.NotNull(await checker.CheckAsync());
        Assert.Equal(2, _github.Requests.Count);
    }

    [Fact]
    public async Task The_time_of_the_check_is_saved_in_the_settings_even_when_it_failed()
    {
        _github.Throw(new HttpRequestException());

        await Checker().CheckAsync();
        await Checker().CheckAsync();

        Assert.Equal(_now, AppSettings.Load(Settings).LastUpdateCheck);
        Assert.Single(_github.Requests);
    }

    [Fact]
    public async Task A_clock_set_back_does_not_block_the_check_forever()
    {
        _github.Respond("""{"tag_name":"v1.7.0"}""");
        await Checker().CheckAsync();
        _now = _now.AddDays(-3);

        await Checker().CheckAsync();

        Assert.Equal(2, _github.Requests.Count);
    }

    [Fact]
    public async Task When_the_check_is_off_nothing_is_requested_or_written()
    {
        new AppSettings { UpdateCheck = false, Language = "en" }.Save(Settings);
        _github.Respond("""{"tag_name":"v9.0.0"}""");

        Assert.Null(await Checker().CheckAsync());

        Assert.Empty(_github.Requests);
        Assert.Null(AppSettings.Load(Settings).LastUpdateCheck);
        Assert.Equal("en", AppSettings.Load(Settings).Language);
    }

    [Fact]
    public async Task A_build_without_a_version_never_asks()
    {
        _github.Respond("""{"tag_name":"v9.0.0"}""");

        Assert.Null(await Checker("0.0.0-dev").CheckAsync());
        Assert.Empty(_github.Requests);
    }

    [Fact]
    public async Task The_check_is_on_by_default_and_a_missing_or_broken_settings_file_keeps_it_on()
    {
        Assert.True(new AppSettings().UpdateCheck);
        File.WriteAllText(Settings, "{ broken");
        _github.Respond("""{"tag_name":"v1.7.0"}""");

        Assert.NotNull(await Checker().CheckAsync());
    }

    [Fact]
    public async Task A_dismissed_release_stays_hidden_until_a_newer_one_comes()
    {
        _github.Respond("""{"tag_name":"v1.7.0"}""");
        var checker = Checker();
        var update = await checker.CheckAsync();
        checker.Dismiss(update!);

        _now = _now.AddDays(2);
        Assert.Null(await checker.CheckAsync());

        _github.Respond("""{"tag_name":"v1.8.0"}""");
        _now = _now.AddDays(2);
        Assert.Equal("v1.8.0", (await checker.CheckAsync())!.Tag);
    }

    [Fact]
    public async Task A_forced_check_ignores_the_setting_and_the_limit_and_writes_nothing()
    {
        new AppSettings { UpdateCheck = false }.Save(Settings);
        _github.Respond("""{"tag_name":"v9.9.9"}""");
        var before = File.ReadAllText(Settings);

        Assert.NotNull(await Checker().CheckAsync(force: true));
        Assert.NotNull(await Checker().CheckAsync(force: true));

        Assert.Equal(2, _github.Requests.Count);
        Assert.Equal(before, File.ReadAllText(Settings));
    }

    private sealed record Seen(HttpMethod Method, string Uri, string UserAgent, string? Body, bool HasCookiesOrAuthorization);

    private sealed class FakeGitHub : HttpMessageHandler
    {
        private Func<HttpResponseMessage> _answer = () => new HttpResponseMessage(HttpStatusCode.NotFound);

        public List<Seen> Requests { get; } = [];

        public void Respond(string body, HttpStatusCode status = HttpStatusCode.OK) =>
            _answer = () => new HttpResponseMessage(status) { Content = new StringContent(body) };

        public void Throw(Exception exception) => _answer = () => throw exception;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(new Seen(
                request.Method, request.RequestUri!.AbsoluteUri, request.Headers.UserAgent.ToString(),
                request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken),
                request.Headers.Authorization is not null || request.Headers.Contains("Cookie")));
            return _answer();
        }
    }
}
