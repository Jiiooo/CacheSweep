using System.Text.RegularExpressions;
using CacheSweep.Core.Exploring;
using CacheSweep.Core.Knowledge;
using CacheSweep.Core.Rules;

namespace CacheSweep.Core.Ai;

/// <summary>A local language model. It only turns a question into text.</summary>
public interface IFolderExplainer
{
    Task<string> ExplainAsync(FolderQuestion question, CancellationToken cancellationToken);
}

/// <summary>
/// What the model guessed. It is text and nothing else: no path, no action, and it is never turned
/// into a rule or a knowledge base entry.
/// </summary>
public sealed record AiGuess(string Text, bool Cached = false)
{
    public Safety Safety => Safety.ReviewOnly;
}

/// <summary>Asks the model about folders the knowledge base does not cover, within a time and length limit.</summary>
public sealed partial class FolderAdvisor(
    IFolderExplainer explainer, TimeSpan timeout, AiAnswerCache? cache = null, string modelFileName = "")
{
    public const int MaxAnswerLength = 600;

    [GeneratedRegex(@"<think>.*?(</think>|$)|<\|[^|]*\|>", RegexOptions.Singleline)]
    private static partial Regex Markup();

    /// <returns>Null when the knowledge base already explains the folder, or the model said nothing.</returns>
    /// <exception cref="TimeoutException">The model took too long.</exception>
    public async Task<AiGuess?> AskAsync(
        FolderNode folder, KnownFolder? known, string language, string userName, string userProfile,
        CancellationToken cancellationToken, bool bypassCache = false)
    {
        if (known is not null)
            return null;

        var question = FolderPrompt.Ask(
            folder.Path, folder.Children.Select(c => c.Name), folder.Bytes, language, userName, userProfile);
        var key = AiAnswerCache.KeyOf(modelFileName, question);
        if (!bypassCache && cache?.Get(key) is { } remembered)
            return new AiGuess(remembered, Cached: true);

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);

        string answer;
        try
        {
            answer = await explainer.ExplainAsync(question, limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException();
        }

        // A model may simply stop at a cancellation instead of throwing.
        cancellationToken.ThrowIfCancellationRequested();
        if (limit.IsCancellationRequested)
            throw new TimeoutException();

        // The text is shown as it is, so Markdown marks are removed too.
        answer = Markup().Replace(answer, "").Replace("**", "").Replace("`", "").Trim();
        if (answer.Length > MaxAnswerLength)
            answer = answer[..MaxAnswerLength].TrimEnd() + "…";

        if (answer.Length == 0)
            return null;

        cache?.Put(key, answer);
        return new AiGuess(answer);
    }
}
