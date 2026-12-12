using System.Net.Http.Headers;
using System.Text.Json;

namespace CacheSweep.Core.Updates;

/// <summary>A newer release. The page is always the project's own release page for that tag.</summary>
public sealed record UpdateInfo(string Tag, ReleaseVersion Version, Uri Page);

/// <summary>
/// Asks GitHub once a day whether a newer release exists. It sends nothing but a generic User-Agent, and never
/// downloads or installs anything: the user opens the release page and decides. Every failure is silent.
/// </summary>
public sealed class UpdateChecker(
    HttpClient http, string settingsPath, ReleaseVersion current, Func<DateTimeOffset> now)
{
    public const string LatestReleaseUrl = "https://api.github.com/repos/Jiiooo/CacheSweep/releases/latest";
    public const string ReleasePageUrl = "https://github.com/Jiiooo/CacheSweep/releases/tag/";

    private static readonly TimeSpan Interval = TimeSpan.FromHours(24);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);
    private const long MaxResponseBytes = 1_000_000;

    /// <summary>The User-Agent has the version and nothing else.</summary>
    public static string UserAgentFor(ReleaseVersion version) => $"CacheSweep/{version}";

    /// <summary>
    /// Returns the newer release, or null when there is none, the check is off or not due yet, or anything
    /// failed. Within a day the answer of the last check is reused without any request.
    /// </summary>
    /// <param name="force">Ignores the setting and the daily limit and writes nothing. For debug builds.</param>
    public async Task<UpdateInfo?> CheckAsync(CancellationToken cancellationToken = default, bool force = false)
    {
        try
        {
            var settings = AppSettings.Load(settingsPath);
            if (!force && (!settings.UpdateCheck || current.IsUnversioned))
                return null;

            var time = now();
            string? tag;
            if (!force && settings.LastUpdateCheck is { } last && time - last < Interval && time >= last)
            {
                tag = settings.LatestRelease;
            }
            else
            {
                if (!force)
                    settings = settings with { LastUpdateCheck = time };
                tag = await FetchLatestTagAsync(cancellationToken).ConfigureAwait(false);
                if (!force)
                {
                    // A failed request keeps the tag from the last good one.
                    settings = settings with { LatestRelease = tag ?? settings.LatestRelease };
                    settings.Save(settingsPath);
                    tag = settings.LatestRelease;
                }
            }

            if (tag is null || ReleaseVersion.Parse(tag) is not { IsPrerelease: false } version
                || version.CompareTo(current) <= 0)
                return null;

            if (!force && settings.DismissedRelease == tag)
                return null;

            return new UpdateInfo(tag, version, new Uri(ReleasePageUrl + Uri.EscapeDataString(tag)));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>Hides this release until a newer one appears.</summary>
    public void Dismiss(UpdateInfo update)
    {
        try
        {
            (AppSettings.Load(settingsPath) with { DismissedRelease = update.Tag }).Save(settingsPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not being able to remember a dismissal is not worth a message.
        }
    }

    private async Task<string?> FetchLatestTagAsync(CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Timeout);

        using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseUrl);
        request.Headers.UserAgent.Add(ProductInfoHeaderValue.Parse(UserAgentFor(current)));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxResponseBytes)
                return null;

            var json = await response.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false);
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("tag_name", out var name) || name.ValueKind != JsonValueKind.String)
                return null;

            // Only a tag that parses as a version is kept, so what is stored and shown is always a clean tag.
            var tag = name.GetString();
            return tag is not null && tag.StartsWith('v') && ReleaseVersion.Parse(tag) is not null ? tag : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException
                                       or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }
}
