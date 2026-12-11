namespace CacheSweep.Core.Ai;

/// <summary>A model file pinned by address, size and hash. Nothing else is ever downloaded.</summary>
public sealed record AiModel(
    string Name, string FileName, Uri Url, long SizeBytes, string Sha256, string License)
{
    /// <summary>The official Qwen GGUF build, pinned to one repository revision.</summary>
    public static AiModel Default { get; } = new(
        "Qwen3 0.6B (Q8_0)",
        "Qwen3-0.6B-Q8_0.gguf",
        new Uri("https://huggingface.co/Qwen/Qwen3-0.6B-GGUF/resolve/23749fefcc72300e3a2ad315e1317431b06b590a/Qwen3-0.6B-Q8_0.gguf"),
        639_446_688,
        "9465e63a22add5354d9bb4b99e90117043c7124007664907259bd16d043bb031",
        "Apache 2.0");
}
