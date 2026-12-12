namespace CacheSweep.Core.Ai;

/// <summary>
/// The llama.cpp native libraries, pinned by address, size and hash. They are built from the exact contents of
/// the LLamaSharp.Backend.Cpu and LLamaSharp.Backend.Vulkan.Windows NuGet packages (without the unused
/// multimodal library) by <c>build/make-runtime.ps1</c> and are not part of the exe.
/// </summary>
/// <param name="Files">The only files the archive may contain, as relative paths with forward slashes.</param>
public sealed record AiRuntime(
    string Version, string FileName, Uri Url, long SizeBytes, string Sha256, string License, IReadOnlyList<string> Files)
{
    /// <summary>The CPU variants LLamaSharp ships, from the oldest instruction set to the newest.</summary>
    public static readonly IReadOnlyList<string> CpuVariants = ["noavx", "avx", "avx2", "avx512"];

    /// <summary>The Vulkan build sits in its own folder and still needs a CPU variant next to it.</summary>
    public const string VulkanFolder = "vulkan";

    /// <summary>Everything the app loads, and nothing else.</summary>
    public static IReadOnlyList<string> ExpectedFiles { get; } =
    [
        .. CpuVariants.SelectMany(v => new[] { "ggml-base.dll", "ggml-cpu.dll", "ggml.dll", "llama.dll" }.Select(f => $"{v}/{f}")),
        .. new[] { "ggml-base.dll", "ggml-vulkan.dll", "ggml.dll", "llama.dll" }.Select(f => $"{VulkanFolder}/{f}")
    ];

    /// <summary>The release tag is fixed per runtime version, so the address never points at "latest".</summary>
    public static string TagFor(string version) => $"runtime-{version}";

    /// <summary>Version 0.30.0, attached to the GitHub Release tagged <c>runtime-0.30.0</c>.</summary>
    public static AiRuntime Default { get; } = new(
        "0.30.0",
        "llama-runtime-0.30.0-win-x64.zip",
        new Uri("https://github.com/Jiiooo/CacheSweep/releases/download/runtime-0.30.0/llama-runtime-0.30.0-win-x64.zip"),
        23_274_298,
        "29d3931acd01ee83c0030f664bd48ffc3f89a8e6f88730744414c08ce1d20eb5",
        "MIT",
        ExpectedFiles);
}
