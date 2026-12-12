using System.Collections.Concurrent;
using CacheSweep.App.Localization;
using CacheSweep.App.Services;
using CacheSweep.Core;
using CacheSweep.Core.Platform;
using CacheSweep.Core.Rules;

// The view models read static state (the language), so tests never run side by side.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace CacheSweep.App.Tests;

/// <summary>
/// Stands in for the UI thread: progress reports and command continuations are queued and run in order
/// on the calling thread, as in the real app. Without it a late report could race the end of a scan.
/// </summary>
public sealed class PumpContext : SynchronizationContext
{
    private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = [];

    public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

    public override void Send(SendOrPostCallback d, object? state) => d(state);

    public static void Run(Func<Task> body)
    {
        var previous = Current;
        var context = new PumpContext();
        SetSynchronizationContext(context);
        try
        {
            var task = body();
            task.ContinueWith(_ => context._queue.CompleteAdding(), TaskScheduler.Default);
            foreach (var (callback, state) in context._queue.GetConsumingEnumerable())
                callback(state);
            task.GetAwaiter().GetResult();
        }
        finally
        {
            SetSynchronizationContext(previous);
        }
    }
}

public sealed class FakeDialogs : IDialogService
{
    public bool Answer { get; set; }
    public IReadOnlyList<string>? Picked { get; set; }
    public List<string> Questions { get; } = [];

    public bool Confirm(string message, string title)
    {
        Questions.Add(message);
        return Answer;
    }

    public IReadOnlyList<string>? PickFolders(string title) => Picked;
}

/// <summary>Moves into nothing: the file or folder is simply removed, and nothing touches the real bin.</summary>
public sealed class FakeRecycleBin : IRecycleBin
{
    public List<string> Moved { get; } = [];

    public RecycleBinStats? Query() => new(0, 0);

    public bool Empty() => true;

    public bool Supports(string path) => true;

    public bool Move(string path)
    {
        Moved.Add(path);
        if (Directory.Exists(path))
            Directory.Delete(path, recursive: true);
        else
            File.Delete(path);
        return true;
    }
}

/// <summary>Leaves the language as it found it, whatever a test switched it to.</summary>
public abstract class LanguageTest : IDisposable
{
    private readonly string _before = Text.Language;

    protected LanguageTest() => Text.Use(AppLanguage.English);

    public virtual void Dispose() => Text.Use(_before);
}

public static class Rules
{
    public static CleanupRule Make(string id, string path, Safety safety, CleanAction? action = null) => new()
    {
        Id = id,
        Name = id,
        Category = "Test",
        Paths = [path],
        Safety = safety,
        Action = action ?? (safety is Safety.Safe or Safety.Caution ? CleanAction.Delete : CleanAction.None),
    };

    public static RuleLoadResult Of(params CleanupRule[] rules) => new(rules, []);
}
