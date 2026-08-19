namespace ExLlamaSharp.Engine;

/// <summary>
/// Parameters for a text completion / generation job.
/// </summary>
public sealed record CompletionRequest
{
    /// <summary>Raw prompt text (already template-formatted if chat).</summary>
    public required string Prompt { get; init; }

    /// <summary>Pre-tokenized prompt; when set, <see cref="Prompt"/> is ignored for native submit.</summary>
    public int[]? PromptTokens { get; init; }

    public int MaxNewTokens { get; init; } = 256;

    public float Temperature { get; init; } = 0.7f;

    public float TopP { get; init; } = 0.9f;

    public int TopK { get; init; } = 40;

    /// <summary>Higher values are scheduled sooner. Default 0.</summary>
    public int Priority { get; init; }

    /// <summary>Stop generation when this token id is produced; -1 = none.</summary>
    public int StopTokenId { get; init; } = -1;

    /// <summary>Stop strings (model-specific EOT / chat markers).</summary>
    public IReadOnlyList<string>? StopStrings { get; init; }

    /// <summary>
    /// When set, the EXL3 worker applies the loaded model's Hugging Face chat template
    /// instead of the Llama-3 prompt in <see cref="Prompt"/>.
    /// </summary>
    public IReadOnlyList<ChatMessage>? Messages { get; init; }

    public Guid? JobId { get; init; }

    public float MinP { get; init; }

    public float PresencePenalty { get; init; }

    public float FrequencyPenalty { get; init; }

    public long? Seed { get; init; }

    public IReadOnlyDictionary<int, float>? LogitBias { get; init; }

    public bool Logprobs { get; init; }

    public int TopLogprobs { get; init; }

    public string? JsonSchema { get; init; }

    public string? ToolsJson { get; init; }

    public string? ToolChoice { get; init; }

    public IReadOnlyList<string>? LoraPaths { get; init; }

    public IReadOnlyList<string>? ImageUrls { get; init; }
}
