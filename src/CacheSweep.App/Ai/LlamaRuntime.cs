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
/// Runs the downloaded model with llama.cpp, on a GPU through Vulkan or on the CPU. The model is
/// loaded on first use and stays in memory until <see cref="UnloadAsync"/>. Calls are not thread safe;
/// <see cref="DeviceExplainer"/> makes them one at a time.
/// </summary>
public sealed class LlamaRuntime(string modelPath) : IModelRuntime
{
    private const uint ContextSize = 2048;
    private const int MaxTokens = 180;
    private const string EndOfTurn = "<|im_end|>";

    private static readonly Lazy<NativeLibraries> Native = new(LoadNativeLibraries);

    private LLamaWeights? _weights;
    private int _loadedLayers;

    private sealed record NativeLibraries(bool Vulkan, string? Gpu);

    public string? FindGpu() => Native.Value.Gpu;

    public Task UnloadAsync()
    {
        _weights?.Dispose();
        _weights = null;
        return Task.CompletedTask;
    }

    /// <summary>
    /// Loads the native llama.cpp libraries; used to check a published exe. On a computer with Vulkan,
    /// the GPU libraries have to load too.
    /// </summary>
    public static bool CanLoadRuntime()
    {
        try
        {
            var libraries = Native.Value;
            return NativeApi.llama_max_devices() > 0
                   && (libraries.Vulkan || !NativeLibrary.TryLoad("vulkan-1.dll", out _));
        }
        catch (Exception)
        {
            return false;
        }
    }

    // On .NET 8 LLamaSharp does not look for the CPU variants itself, so the libraries are loaded here
    // by full path, dependencies first. Its P/Invoke calls then bind to the modules already loaded.
    // The Vulkan build differs only in ggml, llama and the extra ggml-vulkan, and it still needs a CPU
    // variant. A loaded set cannot be swapped, so the choice is made once.
    private static NativeLibraries LoadNativeLibraries()
    {
        var variant = Avx512F.IsSupported && Avx512BW.IsSupported ? "avx512"
            : Avx2.IsSupported ? "avx2"
            : Avx.IsSupported ? "avx"
            : "noavx";
        var relative = Path.Combine("runtimes", "win-x64", "native");

        // A single-file exe unpacks its native libraries to a temporary folder, not next to the exe.
        var roots = (AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Prepend(AppContext.BaseDirectory);
        var native = roots.Select(root => Path.Combine(root, relative))
                         .FirstOrDefault(d => File.Exists(Path.Combine(d, variant, "llama.dll")))
                     ?? throw new DllNotFoundException("The llama.cpp libraries are missing.");

        var cpu = Path.Combine(native, variant);
        var vulkan = Path.Combine(native, "vulkan");

        // vulkan-1.dll comes with the graphics driver. Without it the CPU build is used.
        var useVulkan = NativeLibrary.TryLoad("vulkan-1.dll", out _)
                        && File.Exists(Path.Combine(vulkan, "ggml-vulkan.dll"));
        NativeLibrary.Load(Path.Combine(useVulkan ? vulkan : cpu, "ggml-base.dll"));
        NativeLibrary.Load(Path.Combine(cpu, "ggml-cpu.dll"));
        if (useVulkan)
            NativeLibrary.Load(Path.Combine(vulkan, "ggml-vulkan.dll"));

        var directory = useVulkan ? vulkan : cpu;
        var ggml = NativeLibrary.Load(Path.Combine(directory, "ggml.dll"));
        NativeLibrary.Load(Path.Combine(directory, "llama.dll"));

        NativeLibraryConfig.All.WithLogCallback((_, _) => { });
        return new NativeLibraries(useVulkan, useVulkan ? GpuName(ggml) : null);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nuint DeviceCount();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr DeviceAt(nuint index);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int DeviceType(IntPtr device);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr DeviceDescription(IntPtr device);

    // LLamaSharp does not expose the device list. llama.cpp uses integrated GPUs only when there is no
    // discrete one, so the name is chosen the same way, whatever the order of the list.
    private static string? GpuName(IntPtr ggml)
    {
        const int Gpu = 1, IntegratedGpu = 2;
        var baseLibrary = NativeLibrary.Load("ggml-base.dll");
        T Function<T>(IntPtr library, string name) =>
            Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, name));

        try
        {
            var count = Function<DeviceCount>(ggml, "ggml_backend_dev_count")();
            var at = Function<DeviceAt>(ggml, "ggml_backend_dev_get");
            var type = Function<DeviceType>(baseLibrary, "ggml_backend_dev_type");
            var description = Function<DeviceDescription>(baseLibrary, "ggml_backend_dev_description");

            var devices = Enumerable.Range(0, (int)count).Select(i => at((nuint)i)).ToList();
            var found = devices.FirstOrDefault(d => type(d) == Gpu);
            if (found == IntPtr.Zero)
                found = devices.FirstOrDefault(d => type(d) == IntegratedGpu);
            if (found != IntPtr.Zero)
                return Marshal.PtrToStringUTF8(description(found));
        }
        catch (EntryPointNotFoundException)
        {
            // A different llama.cpp build: stay on the CPU rather than guess.
        }

        return null;
    }

    public async Task<string> RunAsync(int gpuLayers, FolderQuestion question, CancellationToken cancellationToken)
    {
        _ = Native.Value;
        var parameters = new ModelParams(modelPath)
        {
            ContextSize = ContextSize,
            GpuLayerCount = gpuLayers,
            Threads = Math.Max(1, Environment.ProcessorCount / 2),
            // With no layers on the GPU, nothing else may go there either.
            NoKqvOffload = gpuLayers == 0,
            OpOffload = gpuLayers != 0
        };
        if (_weights is null || _loadedLayers != gpuLayers)
        {
            await UnloadAsync();
            _weights = await LLamaWeights.LoadFromFileAsync(parameters, cancellationToken);
            _loadedLayers = gpuLayers;
        }

        var executor = new StatelessExecutor(_weights, parameters);
        var inference = new InferenceParams
        {
            MaxTokens = MaxTokens,
            AntiPrompts = [EndOfTurn],
            SamplingPipeline = new DefaultSamplingPipeline { Temperature = 0.3f, RepeatPenalty = 1.1f }
        };

        var answer = new StringBuilder();
        await foreach (var piece in executor.InferAsync(FolderPrompt.ToChatMl(question), inference, cancellationToken))
            answer.Append(piece);

        cancellationToken.ThrowIfCancellationRequested();
        return answer.ToString().Replace(EndOfTurn, "");
    }
}
