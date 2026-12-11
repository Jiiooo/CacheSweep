namespace CacheSweep.Core.Ai;

/// <summary>The inference engine: it answers with a given number of model layers on the GPU.</summary>
public interface IModelRuntime
{
    /// <returns>The name of a usable GPU, or null when there is none.</returns>
    string? FindGpu();

    Task<string> RunAsync(int gpuLayers, FolderQuestion question, CancellationToken cancellationToken);

    /// <summary>Frees the model's memory and its file handle.</summary>
    Task UnloadAsync();
}

/// <param name="Gpu">Null when the answer came from the CPU.</param>
public sealed record AiDevice(string? Gpu, bool Partial = false);

/// <summary>
/// Tries the whole model on the GPU, then part of it, then the CPU. The first step that answers is
/// kept until the model is unloaded.
/// </summary>
public sealed class DeviceExplainer(IModelRuntime runtime) : IFolderExplainer
{
    /// <summary>More than any model has, so every layer goes to the GPU.</summary>
    public const int AllLayers = 999;

    /// <summary>About two thirds of Qwen3 4B, for when other programs already use video memory.</summary>
    public const int PartialLayers = 24;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _step;

    /// <summary>Where the last answer was made; null before the first one.</summary>
    public AiDevice? Device { get; private set; }

    public Task<string> ExplainAsync(FolderQuestion question, CancellationToken cancellationToken) =>
        Task.Run(() => RunAsync(question, cancellationToken), cancellationToken);

    public async Task UnloadAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await runtime.UnloadAsync().ConfigureAwait(false);
            _step = 0;
            Device = null;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<string> RunAsync(FolderQuestion question, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var gpu = runtime.FindGpu();
            int[] plan = gpu is null ? [0] : [AllLayers, PartialLayers, 0];

            for (var step = Math.Min(_step, plan.Length - 1); ; step++)
            {
                _step = step;
                try
                {
                    var answer = await runtime.RunAsync(plan[step], question, cancellationToken).ConfigureAwait(false);
                    Device = plan[step] == 0 ? new AiDevice(null) : new AiDevice(gpu, plan[step] != AllLayers);
                    return answer;
                }
                catch (Exception) when (!cancellationToken.IsCancellationRequested)
                {
                    // Native loading and inference fail in many ways, such as too little video memory.
                    await runtime.UnloadAsync().ConfigureAwait(false);
                    if (step < plan.Length - 1)
                        continue;

                    // Nothing worked: the next question starts from the top again.
                    _step = 0;
                    Device = null;
                    throw;
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }
}
