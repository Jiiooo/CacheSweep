namespace CacheSweep.Core.Ai;

/// <summary>A model file pinned by address, size and hash. Nothing else is ever downloaded.</summary>
public sealed record AiModel(
    string Name, string FileName, Uri Url, long SizeBytes, string Sha256, string License)
{
    /// <summary>
    /// File names of models this one replaces. They are never loaded, and are deleted once this one
    /// has been verified.
    /// </summary>
    public IReadOnlyList<string> Replaces { get; init; } = [];

    /// <summary>The official Qwen GGUF build, pinned to one repository revision.</summary>
    public static AiModel Default { get; } = new(
        "Qwen3 4B (Q4_K_M)",
        "Qwen3-4B-Q4_K_M.gguf",
        new Uri("https://huggingface.co/Qwen/Qwen3-4B-GGUF/resolve/bc640142c66e1fdd12af0bd68f40445458f3869b/Qwen3-4B-Q4_K_M.gguf"),
        2_497_280_256,
        "7485fe6f11af29433bc51cab58009521f205840f5b4ae3a32fa7f92e8534fdf5",
        "Apache 2.0")
    {
        Replaces = ["Qwen3-0.6B-Q8_0.gguf"]
    };
}
