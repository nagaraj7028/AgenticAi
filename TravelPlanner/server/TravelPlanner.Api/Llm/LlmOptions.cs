using System.ComponentModel.DataAnnotations;
using TravelPlanner.Api.Observability;

namespace TravelPlanner.Api.Llm;

public enum LlmProvider
{
    // Google's native SDK; required for Gemini 3 tool calling (it round-trips thought signatures).
    Gemini,
    OpenAICompatible,
    AzureOpenAI,
}

public sealed class LlmOptions
{
    public const string SectionName = "Llm";

    public LlmProvider Provider { get; set; } = LlmProvider.Gemini;

    // Not used by Gemini. Azure OpenAI must use the v1 endpoint: https://<resource>.openai.azure.com/openai/v1/
    public Uri? Endpoint { get; set; }

    // Model name, or the deployment name for Azure OpenAI.
    [Required]
    public string? Model { get; set; }

    // Optional second model used when the primary is overloaded or rate limited.
    public string? FallbackModel { get; set; }

    // Max model round trips that request tools per call; stops runaway agent loops.
    [Range(1, 20)]
    public int MaxToolRounds { get; set; } = 8;

    // Vector size is fixed in code because the vector store schema depends on it.
    public const int EmbeddingDimensions = 768;

    // e.g. gemini-embedding-001 (Gemini), text-embedding-3-small (OpenAI), nomic-embed-text (Ollama).
    [Required]
    public string? EmbeddingModel { get; set; } = "gemini-embedding-001";

    // Keep out of appsettings.json: use user-secrets locally and Key Vault / env vars in Azure.
    public string? ApiKey { get; set; }

    // Price per million tokens by model name, used only to estimate cost in telemetry and plan usage.
    public Dictionary<string, ModelPrice> Pricing { get; set; } = [];
}
