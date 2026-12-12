namespace CacheSweep.Core.Ai;

public enum AiPart { Runtime, Model }

/// <param name="Bytes">Received so far, over all parts that are being downloaded.</param>
public sealed record AiSetupProgress(AiPart Part, ModelDownloadStage Stage, long Bytes, long TotalBytes);

/// <summary>One thing the AI still needs: what it is, how big, and where it comes from.</summary>
public sealed record AiDownloadItem(AiPart Part, string Name, long SizeBytes, string Host, string License);

/// <summary>
/// The model and the runtime together. Only what is missing is downloaded, the runtime first, so a user who
/// has the model from an older version gets just the runtime.
/// </summary>
public sealed class AiSetup(ModelStore model, RuntimeStore runtime)
{
    public ModelStore Model => model;
    public RuntimeStore Runtime => runtime;

    public bool IsReady => model.IsInstalled && runtime.IsInstalled;

    public IReadOnlyList<AiDownloadItem> Missing
    {
        get
        {
            var items = new List<AiDownloadItem>();
            if (!runtime.IsInstalled)
                items.Add(new(AiPart.Runtime, $"llama.cpp {runtime.Runtime.Version}", runtime.Runtime.SizeBytes,
                    runtime.Runtime.Url.Host, runtime.Runtime.License));
            if (!model.IsInstalled)
                items.Add(new(AiPart.Model, model.Model.Name, model.Model.SizeBytes, model.Model.Url.Host,
                    model.Model.License));
            return items;
        }
    }

    public long MissingBytes => Missing.Sum(i => i.SizeBytes);

    /// <summary>Something is on disk that Remove would delete.</summary>
    public bool HasFiles =>
        model.IsInstalled || model.PartialBytes > 0 || model.HasReplacedModel || runtime.HasFiles;

    public async Task DownloadAsync(
        IProgress<AiSetupProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var items = Missing;
        var total = items.Sum(i => i.SizeBytes);
        long before = 0;
        foreach (var item in items)
        {
            var start = before;
            var part = item.Part;
            // Reports go straight to the caller's progress, which posts them to the UI thread itself.
            var direct = progress is null ? null : new Direct(p => progress.Report(new(part, p.Stage, start + p.Bytes, total)));
            if (part == AiPart.Runtime)
                await runtime.DownloadAsync(direct, cancellationToken).ConfigureAwait(false);
            else
                await model.DownloadAsync(direct, cancellationToken).ConfigureAwait(false);
            before += item.SizeBytes;
        }
    }

    private sealed class Direct(Action<ModelDownloadProgress> report) : IProgress<ModelDownloadProgress>
    {
        public void Report(ModelDownloadProgress value) => report(value);
    }

    /// <summary>Removes the model and the runtime folder. Nothing else is touched.</summary>
    public void Remove()
    {
        model.Remove();
        runtime.Remove();
    }
}
