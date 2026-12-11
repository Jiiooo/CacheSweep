using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Text;
using CacheSweep.Core.Ai;
using LLama;
using LLama.Common;
using LLama.Native;
using LLama.Sampling;

namespace CacheSweep.App.Ai;

/// <summary>
/// Runs the downloaded model with llama.cpp on the CPU. The model is loaded on first use, on a
/// background thread, and stays in memory until <see cref="UnloadAsync"/>.
/// </summary>
public sealed class LlamaFolderExplainer(string modelPath) : IFolderExplainer
{
    private const uint ContextSize = 2048;
    private const int MaxTokens = 180;
    private const string EndOfTurn = "<|im_end|>";

    private static readonly Lazy<bool> Native = new(LoadNativeLibraries);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private LLamaWeights? _weights;

    public Task<string> ExplainAsync(FolderQuestion question, CancellationToken cancellationToken) =>
        Task.Run(() => RunAsync(question, cancellationToken), cancellationToken);

    /// <summary>Frees the memory and the file handle, so the model file can be removed.</summary>
    public async Task UnloadAsync()
    {
        await _gate.WaitAsync();
        try
        {
            _weights?.Dispose();
            _weights = null;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Loads the native llama.cpp libraries; used to check a published exe.</summary>
    public static bool CanLoadRuntime()
    {
        try
        {
            _ = Native.Value;
            return NativeApi.llama_max_devices() > 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    // On .NET 8 LLamaSharp does not look for the CPU variants itself, so the libraries are loaded here
    // by full path, dependencies first. Its P/Invoke calls then bind to the modules already loaded.
    private static bool LoadNativeLibraries()
    {
        var variant = Avx512F.IsSupported && Avx512BW.IsSupported ? "avx512"
            : Avx2.IsSupported ? "avx2"
            : Avx.IsSupported ? "avx"
            : "noavx";
        var relative = Path.Combine("runtimes", "win-x64", "native", variant);

        // A single-file exe unpacks its native libraries to a temporary folder, not next to the exe.
        var roots = (AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Prepend(AppContext.BaseDirectory);
        var directory = roots.Select(root => Path.Combine(root, relative))
                            .FirstOrDefault(d => File.Exists(Path.Combine(d, "llama.dll")))
                        ?? throw new DllNotFoundException("The llama.cpp libraries are missing.");

        foreach (var name in new[] { "ggml-base", "ggml-cpu", "ggml", "llama" })
            NativeLibrary.Load(Path.Combine(directory, name + ".dll"));

        NativeLibraryConfig.All.WithLogCallback((_, _) => { });
        return true;
    }

    private async Task<string> RunAsync(FolderQuestion question, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            _ = Native.Value;
            var parameters = new ModelParams(modelPath)
            {
                ContextSize = ContextSize,
                GpuLayerCount = 0,
                Threads = Math.Max(1, Environment.ProcessorCount / 2)
            };
            _weights ??= await LLamaWeights.LoadFromFileAsync(parameters, cancellationToken);

            var executor = new StatelessExecutor(_weights, parameters);
            var inference = new InferenceParams
            {
                MaxTokens = MaxTokens,
                AntiPrompts = [EndOfTurn],
                SamplingPipeline = new DefaultSamplingPipeline { Temperature = 0.3f, RepeatPenalty = 1.1f }
            };

            var answer = new StringBuilder();
            await foreach (var piece in executor.InferAsync(
                               FolderPrompt.ToChatMl(question), inference, cancellationToken))
                answer.Append(piece);

            cancellationToken.ThrowIfCancellationRequested();
            return answer.ToString().Replace(EndOfTurn, "");
        }
        finally
        {
            _gate.Release();
        }
    }
}
