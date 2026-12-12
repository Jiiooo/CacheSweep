using System.IO.Compression;
using System.Security.Cryptography;

namespace CacheSweep.Core.Ai;

/// <summary>The runtime archive holds something it must not. Nothing was extracted.</summary>
public sealed class RuntimeArchiveException(string message) : IOException(message);

/// <summary>
/// Keeps the llama.cpp libraries in one folder per version, next to the model folder. It downloads the pinned
/// zip to a ".part" file, checks its SHA-256, and extracts only the expected file names. It writes and removes
/// nothing outside its own root folder.
/// </summary>
public sealed class RuntimeStore(AiRuntime runtime, string root, HttpClient http)
{
    private static readonly TimeSpan StallLimit = TimeSpan.FromSeconds(60);

    public static string DefaultRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "CacheSweep", "runtime");

    public AiRuntime Runtime => runtime;

    /// <summary>The folder the app loads the libraries from.</summary>
    public string Folder => Path.Combine(root, runtime.Version);

    private string PartPath => Path.Combine(root, runtime.FileName + ".part");
    private string StagingPath => Folder + ".part";

    /// <summary>Only a fully extracted folder gets its real name, so its files are enough to check.</summary>
    public bool IsInstalled => runtime.Files.All(f => File.Exists(Path.Combine(Folder, f)));

    /// <summary>Something of the runtime is on disk, so Remove has work to do.</summary>
    public bool HasFiles => Directory.Exists(Folder) || Directory.Exists(StagingPath) || File.Exists(PartPath);

    public async Task DownloadAsync(
        IProgress<ModelDownloadProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var local = IsLocalFile(runtime.Url);
        if (!local && runtime.Url.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("The runtime must be downloaded over HTTPS.");

        Directory.CreateDirectory(root);
        if (local)
            await CopyLocalAsync(progress, cancellationToken).ConfigureAwait(false);
        else
            await FetchAsync(progress, cancellationToken).ConfigureAwait(false);

        progress?.Report(new(ModelDownloadStage.Verifying, runtime.SizeBytes, runtime.SizeBytes));
        string hash;
        await using (var stream = File.OpenRead(PartPath))
            hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));

        if (!hash.Equals(runtime.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(PartPath);
            throw new ModelVerificationException();
        }

        try
        {
            Extract(PartPath);
        }
        finally
        {
            File.Delete(PartPath);
        }
    }

    // A file address is only honoured in a debug build, for testing with a locally built archive. In a release
    // build the runtime can only come from the pinned HTTPS address.
    private static bool IsLocalFile(Uri url)
    {
#if DEBUG
        return url.IsFile;
#else
        return false;
#endif
    }

    private async Task CopyLocalAsync(IProgress<ModelDownloadProgress>? progress, CancellationToken cancellationToken)
    {
        await using (var source = File.OpenRead(runtime.Url.LocalPath))
        await using (var target = new FileStream(PartPath, FileMode.Create, FileAccess.Write, FileShare.None))
            await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
        progress?.Report(new(ModelDownloadStage.Downloading, runtime.SizeBytes, runtime.SizeBytes));
    }

    private async Task FetchAsync(IProgress<ModelDownloadProgress>? progress, CancellationToken cancellationToken)
    {
        // Gives up when the connection stays silent; a slow but moving download goes on.
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stall.CancelAfter(StallLimit);
        long received = 0;
        try
        {
            using var response = await http
                .GetAsync(runtime.Url, HttpCompletionOption.ResponseHeadersRead, stall.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            await using var source = await response.Content.ReadAsStreamAsync(stall.Token).ConfigureAwait(false);
            await using var target = new FileStream(PartPath, FileMode.Create, FileAccess.Write, FileShare.None);

            var buffer = new byte[128 * 1024];
            var reported = 0L;
            int read;
            while ((read = await source.ReadAsync(buffer, stall.Token).ConfigureAwait(false)) > 0)
            {
                stall.CancelAfter(StallLimit);
                received += read;
                if (received > runtime.SizeBytes)
                    break;

                await target.WriteAsync(buffer.AsMemory(0, read), stall.Token).ConfigureAwait(false);
                if (received - reported >= 1_000_000 || received == runtime.SizeBytes)
                {
                    reported = received;
                    progress?.Report(new(ModelDownloadStage.Downloading, received, runtime.SizeBytes));
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IOException("The download stalled.");
        }
        catch (OperationCanceledException)
        {
            // A cancelled runtime download is small, so it is started again rather than continued.
            File.Delete(PartPath);
            throw;
        }

        if (received > runtime.SizeBytes)
        {
            File.Delete(PartPath);
            throw new ModelVerificationException();
        }

        if (received < runtime.SizeBytes)
        {
            File.Delete(PartPath);
            throw new IOException("The download ended early. Try again.");
        }
    }

    /// <summary>
    /// Checks every entry before anything is written: a path that leaves the folder or a name that is not
    /// expected rejects the whole archive. The files go to a staging folder that is renamed when complete.
    /// </summary>
    internal void Extract(string zipPath)
    {
        var allowed = runtime.Files.ToDictionary(f => f, StringComparer.OrdinalIgnoreCase);
        var staging = Path.GetFullPath(StagingPath);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        using var archive = ZipFile.OpenRead(zipPath);
        var files = new List<(ZipArchiveEntry Entry, string Name)>();
        foreach (var entry in archive.Entries)
        {
            var name = entry.FullName.Replace('\\', '/');
            if (name.StartsWith('/') || name.Contains(':') || name.Split('/').Contains(".."))
                throw new RuntimeArchiveException($"The runtime archive has an unsafe path: {entry.FullName}");

            if (name.EndsWith('/'))
                continue;

            if (!allowed.TryGetValue(name, out var expected) || !seen.Add(expected))
                throw new RuntimeArchiveException($"The runtime archive has an unexpected file: {entry.FullName}");

            files.Add((entry, expected));
        }

        if (seen.Count != allowed.Count)
            throw new RuntimeArchiveException("The runtime archive is missing files.");

        if (Directory.Exists(staging))
            Directory.Delete(staging, recursive: true);

        try
        {
            foreach (var (entry, name) in files)
            {
                var target = Path.GetFullPath(Path.Combine(staging, name));
                if (!target.StartsWith(staging + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new RuntimeArchiveException($"The runtime archive has an unsafe path: {entry.FullName}");

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target, overwrite: false);
            }

            if (Directory.Exists(Folder))
                Directory.Delete(Folder, recursive: true);
            Directory.Move(staging, Folder);
        }
        catch
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
            throw;
        }
    }

    /// <summary>Removes this version's folder and its leftovers, then the root if nothing else is in it.</summary>
    public void Remove()
    {
        if (Directory.Exists(Folder))
            Directory.Delete(Folder, recursive: true);
        if (Directory.Exists(StagingPath))
            Directory.Delete(StagingPath, recursive: true);
        // File.Delete throws when the folder itself is missing, as it is for a user who only has the model.
        if (File.Exists(PartPath))
            File.Delete(PartPath);

        if (Directory.Exists(root) && !Directory.EnumerateFileSystemEntries(root).Any())
            Directory.Delete(root);
    }
}
