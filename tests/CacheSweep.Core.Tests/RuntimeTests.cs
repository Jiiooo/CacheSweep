using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using CacheSweep.Core.Ai;

namespace CacheSweep.Core.Tests;

/// <summary>The llama.cpp runtime download: fake archives in a sandbox, no network, no real libraries.</summary>
public sealed class RuntimeTests : IDisposable
{
    private static readonly string[] Names = ["a/one.dll", "a/two.dll", "b/one.dll"];

    private readonly Sandbox _sandbox = new();

    public void Dispose() => _sandbox.Dispose();

    private sealed class FakeServer(byte[] body) : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
        }
    }

    private static byte[] Zip(params string[] entries)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var name in entries)
            {
                using var stream = zip.CreateEntry(name).Open();
                stream.Write("library"u8);
            }

        return memory.ToArray();
    }

    private static AiRuntime Pinned(byte[] archive, string[]? files = null) => new(
        "9.9.9", "runtime.zip", new Uri("https://example.test/runtime.zip"), archive.Length,
        Convert.ToHexString(SHA256.HashData(archive)), "MIT", files ?? Names);

    private RuntimeStore Store(byte[] served, AiRuntime? pin = null) =>
        new(pin ?? Pinned(served), _sandbox.PathOf("runtime"), new HttpClient(new FakeServer(served)));

    [Fact]
    public async Task A_matching_archive_is_extracted_into_the_version_folder()
    {
        var store = Store(Zip(Names));

        await store.DownloadAsync();

        Assert.True(store.IsInstalled);
        Assert.EndsWith(Path.Combine("runtime", "9.9.9"), store.Folder);
        Assert.True(File.Exists(Path.Combine(store.Folder, "b", "one.dll")));
        Assert.False(Directory.Exists(store.Folder + ".part"));
        Assert.Empty(Directory.GetFiles(_sandbox.PathOf("runtime"), "*.part"));
    }

    [Fact]
    public async Task A_hash_mismatch_is_rejected_and_the_file_is_deleted()
    {
        var served = Zip(Names);
        var store = Store(served, Pinned(served) with { Sha256 = new string('0', 64) });

        await Assert.ThrowsAsync<ModelVerificationException>(() => store.DownloadAsync());

        Assert.False(store.IsInstalled);
        Assert.Empty(Directory.GetFileSystemEntries(_sandbox.PathOf("runtime")));
    }

    [Theory]
    [InlineData("../evil.dll")]
    [InlineData("a/../../evil.dll")]
    [InlineData("..\\evil.dll")]
    [InlineData("/evil.dll")]
    [InlineData("C:/evil.dll")]
    public async Task A_path_that_leaves_the_folder_is_rejected(string name)
    {
        var served = Zip([.. Names, name]);
        var store = Store(served);

        await Assert.ThrowsAsync<RuntimeArchiveException>(() => store.DownloadAsync());

        Assert.False(store.IsInstalled);
        Assert.False(File.Exists(_sandbox.PathOf("evil.dll")));
        Assert.False(File.Exists(Path.Combine(_sandbox.Root, "runtime", "evil.dll")));
        Assert.Empty(Directory.GetFileSystemEntries(_sandbox.PathOf("runtime")));
    }

    [Fact]
    public async Task An_unexpected_file_name_rejects_the_whole_archive()
    {
        var served = Zip([.. Names, "a/mtmd.dll"]);
        var store = Store(served);

        await Assert.ThrowsAsync<RuntimeArchiveException>(() => store.DownloadAsync());

        Assert.False(store.IsInstalled);
        Assert.False(Directory.Exists(store.Folder));
        Assert.Empty(Directory.GetFileSystemEntries(_sandbox.PathOf("runtime")));
    }

    [Fact]
    public async Task An_archive_with_a_missing_file_is_rejected()
    {
        var store = Store(Zip(Names[..2]), Pinned(Zip(Names[..2]), Names));

        await Assert.ThrowsAsync<RuntimeArchiveException>(() => store.DownloadAsync());

        Assert.False(store.IsInstalled);
    }

    [Fact]
    public async Task The_runtime_must_come_over_https()
    {
        var served = Zip(Names);
        var server = new FakeServer(served);
        var pin = Pinned(served) with { Url = new Uri("http://example.test/runtime.zip") };

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new RuntimeStore(pin, _sandbox.PathOf("runtime"), new HttpClient(server)).DownloadAsync());

        Assert.Equal(0, server.Requests);
    }

    [Fact]
    public void The_built_in_runtime_is_pinned_to_a_fixed_release_tag()
    {
        var runtime = AiRuntime.Default;

        Assert.Equal("github.com", runtime.Url.Host);
        Assert.Equal(
            $"/Jiiooo/CacheSweep/releases/download/{AiRuntime.TagFor(runtime.Version)}/{runtime.FileName}",
            runtime.Url.AbsolutePath);
        Assert.DoesNotContain("latest", runtime.Url.AbsoluteUri);
        Assert.Matches("^[0-9a-f]{64}$", runtime.Sha256);
        Assert.True(runtime.SizeBytes > 0);
        Assert.DoesNotContain(runtime.Files, f => f.Contains("mtmd"));
        Assert.Equal(runtime.Files.Count, runtime.Files.Distinct().Count());
    }

    private sealed record Fixture(AiSetup Setup, ModelStore Model, RuntimeStore Runtime, FakeServer Server);

    private Fixture Setup(bool model, bool runtime)
    {
        var archive = Zip(Names);
        var server = new FakeServer(archive);
        var http = new HttpClient(server);
        var modelStore = new ModelStore(
            new("Test", "model.gguf", new Uri("https://example.test/model.gguf"), 4, Convert.ToHexString(SHA256.HashData(new byte[4])), "MIT"),
            _sandbox.PathOf("models"), http);
        var runtimeStore = new RuntimeStore(Pinned(archive), _sandbox.PathOf("runtime"), http);
        if (model)
            File.WriteAllBytes(_sandbox.File_(Path.Combine("models", "model.gguf")), new byte[4]);
        if (runtime)
            foreach (var name in Names)
                _sandbox.File_(Path.Combine("runtime", "9.9.9", name));
        return new(new AiSetup(modelStore, runtimeStore), modelStore, runtimeStore, server);
    }

    [Fact]
    public void With_the_model_present_only_the_runtime_is_offered()
    {
        var f = Setup(model: true, runtime: false);

        var missing = Assert.Single(f.Setup.Missing);
        Assert.Equal(AiPart.Runtime, missing.Part);
        Assert.Equal(f.Runtime.Runtime.SizeBytes, f.Setup.MissingBytes);
        Assert.False(f.Setup.IsReady);
    }

    [Fact]
    public async Task Downloading_with_the_model_present_does_not_touch_the_model()
    {
        var f = Setup(model: true, runtime: false);
        var before = File.GetLastWriteTimeUtc(f.Model.ModelPath);

        await f.Setup.DownloadAsync();

        Assert.Equal(1, f.Server.Requests);
        Assert.True(f.Setup.IsReady);
        Assert.Equal(before, File.GetLastWriteTimeUtc(f.Model.ModelPath));
    }

    [Fact]
    public void With_nothing_installed_the_runtime_comes_first_and_both_sizes_are_summed()
    {
        var f = Setup(model: false, runtime: false);

        Assert.Equal([AiPart.Runtime, AiPart.Model], f.Setup.Missing.Select(i => i.Part));
        Assert.Equal(f.Runtime.Runtime.SizeBytes + f.Model.Model.SizeBytes, f.Setup.MissingBytes);
    }

    [Fact]
    public void Nothing_is_offered_when_both_are_installed()
    {
        var f = Setup(model: true, runtime: true);

        Assert.Empty(f.Setup.Missing);
        Assert.True(f.Setup.IsReady);
    }

    [Fact]
    public void Removing_the_model_removes_the_runtime_too_and_nothing_else()
    {
        var f = Setup(model: true, runtime: true);
        var neighbour = _sandbox.File_(Path.Combine("models", "other.txt"));
        var outside = _sandbox.File_("keep.txt");

        f.Setup.Remove();

        Assert.False(f.Model.IsInstalled);
        Assert.False(f.Runtime.IsInstalled);
        Assert.False(Directory.Exists(_sandbox.PathOf("runtime")));
        Assert.True(File.Exists(neighbour));
        Assert.True(File.Exists(outside));
    }

    [Fact]
    public void Removing_keeps_a_runtime_folder_that_holds_other_files()
    {
        var f = Setup(model: true, runtime: true);
        var foreign = _sandbox.File_(Path.Combine("runtime", "notes.txt"));

        f.Setup.Remove();

        Assert.False(f.Runtime.IsInstalled);
        Assert.True(File.Exists(foreign));
    }
}
