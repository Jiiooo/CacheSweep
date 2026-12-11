using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace CacheSweep.Core.Ai;

public enum ModelDownloadStage { Downloading, Verifying }

public sealed record ModelDownloadProgress(ModelDownloadStage Stage, long Bytes, long TotalBytes);

/// <summary>The downloaded file is not the pinned one. It has already been deleted.</summary>
public sealed class ModelVerificationException() : IOException("The downloaded model failed verification.");

/// <summary>
/// Keeps the model in one folder. This is the only code in the app that uses the network. It writes and
/// removes nothing but the model files it knows by name and their ".part" files, in that folder.
/// </summary>
public sealed class ModelStore(AiModel model, string directory, HttpClient http)
{
    private static readonly TimeSpan StallLimit = TimeSpan.FromSeconds(60);

    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "CacheSweep", "models");

    public AiModel Model => model;
    public string ModelPath => Path.Combine(directory, model.FileName);
    private string PartPath => ModelPath + ".part";

    /// <summary>Only a verified file gets the final name, so its length is enough to check here.</summary>
    public bool IsInstalled => new FileInfo(ModelPath) is { Exists: true } file && file.Length == model.SizeBytes;

    /// <summary>Bytes kept from an interrupted download.</summary>
    public long PartialBytes => new FileInfo(PartPath) is { Exists: true } file ? file.Length : 0;

    /// <summary>A model this app downloaded earlier and no longer uses is still on disk.</summary>
    public bool HasReplacedModel => ReplacedFiles().Any(File.Exists);

    // Only the file name is used, so nothing outside the model folder can be named.
    private IEnumerable<string> ReplacedFiles() => model.Replaces
        .Select(name => Path.Combine(directory, Path.GetFileName(name)))
        .SelectMany(path => new[] { path, path + ".part" });

    /// <summary>
    /// Downloads to a temporary file, continuing an earlier attempt if the server allows it, and gives
    /// the file its real name only after the SHA-256 matches. Cancelling keeps the temporary file.
    /// </summary>
    public async Task DownloadAsync(
        IProgress<ModelDownloadProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        if (model.Url.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("The model must be downloaded over HTTPS.");

        Directory.CreateDirectory(directory);
        if (PartialBytes > model.SizeBytes)
            File.Delete(PartPath);

        if (PartialBytes < model.SizeBytes)
            await FetchAsync(progress, cancellationToken).ConfigureAwait(false);

        progress?.Report(new(ModelDownloadStage.Verifying, model.SizeBytes, model.SizeBytes));
        string hash;
        await using (var stream = File.OpenRead(PartPath))
            hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));

        if (!hash.Equals(model.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(PartPath);
            throw new ModelVerificationException();
        }

        File.Move(PartPath, ModelPath, overwrite: true);

        try
        {
            foreach (var old in ReplacedFiles())
                File.Delete(old);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The new model works anyway, and Remove can try again.
        }
    }

    private async Task FetchAsync(IProgress<ModelDownloadProgress>? progress, CancellationToken cancellationToken)
    {
        var offset = PartialBytes;
        using var request = new HttpRequestMessage(HttpMethod.Get, model.Url);
        if (offset > 0)
            request.Headers.Range = new RangeHeaderValue(offset, null);

        // Gives up when the connection stays silent; a slow but moving download goes on.
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stall.CancelAfter(StallLimit);
        try
        {
            using var response = await http
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stall.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            // A server that ignores the range sends the whole file again.
            var resumed = response.StatusCode == HttpStatusCode.PartialContent
                          && response.Content.Headers.ContentRange?.From == offset;
            if (!resumed)
                offset = 0;

            await using var source = await response.Content.ReadAsStreamAsync(stall.Token).ConfigureAwait(false);
            await using var target = new FileStream(PartPath, resumed ? FileMode.Append : FileMode.Create,
                FileAccess.Write, FileShare.None);

            var buffer = new byte[128 * 1024];
            var reported = offset;
            int read;
            while ((read = await source.ReadAsync(buffer, stall.Token).ConfigureAwait(false)) > 0)
            {
                stall.CancelAfter(StallLimit);
                offset += read;
                if (offset > model.SizeBytes)
                    break;

                await target.WriteAsync(buffer.AsMemory(0, read), stall.Token).ConfigureAwait(false);
                if (offset - reported >= 1_000_000 || offset == model.SizeBytes)
                {
                    reported = offset;
                    progress?.Report(new(ModelDownloadStage.Downloading, offset, model.SizeBytes));
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IOException("The download stalled.");
        }

        if (offset > model.SizeBytes)
        {
            File.Delete(PartPath);
            throw new ModelVerificationException();
        }

        if (offset < model.SizeBytes)
            throw new IOException("The download ended early. Try again to continue it.");
    }

    public void Remove()
    {
        File.Delete(ModelPath);
        File.Delete(PartPath);
        foreach (var old in ReplacedFiles().Where(File.Exists))
            File.Delete(old);
    }
}
