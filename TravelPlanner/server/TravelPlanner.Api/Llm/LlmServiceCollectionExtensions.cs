using System.ClientModel;
using System.ClientModel.Primitives;
using Azure.Identity;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OpenAI;
using TravelPlanner.Api.Observability;

namespace TravelPlanner.Api.Llm;

public static class LlmServiceCollectionExtensions
{
    private const string AzureCognitiveServicesScope = "https://cognitiveservices.azure.com/.default";

    public static IServiceCollection AddLlm(this IServiceCollection services)
    {
        services.AddOptions<LlmOptions>()
            .BindConfiguration(LlmOptions.SectionName)
            .ValidateDataAnnotations()
            .Validate(
                o => o.Provider == LlmProvider.AzureOpenAI || !string.IsNullOrWhiteSpace(o.ApiKey),
                "Llm:ApiKey is required unless Llm:Provider is AzureOpenAI.")
            .Validate(
                o => o.Provider == LlmProvider.Gemini || o.Endpoint is not null,
                "Llm:Endpoint is required unless Llm:Provider is Gemini.")
            .ValidateOnStart();

        services.AddChatClient(sp =>
        {
            var options = sp.GetRequiredService<IOptions<LlmOptions>>().Value;
            var createClient = CreateClientFactory(options);
            var loggerFactory = sp.GetService<ILoggerFactory>();
            // Prompts and replies contain user data, so they're kept out of telemetry unless explicitly enabled.
            var captureContent = sp.GetRequiredService<IConfiguration>().GetValue<bool>("Observability:CaptureMessageContent");

            // Per model, outermost first: agent loop -> GenAI telemetry (one span per model call) -> usage/cost -> provider.
            IChatClient Build(string model) => createClient(model)
                .AsBuilder()
                // Runs the agent loop: model asks for tools -> we run them -> send results back -> repeat.
                .UseFunctionInvocation(loggerFactory, loop =>
                {
                    loop.MaximumIterationsPerRequest = options.MaxToolRounds;
                    // Tool errors are our own ArgumentException messages; sharing them lets the model fix its arguments.
                    loop.IncludeDetailedErrors = true;
                    loop.AllowConcurrentInvocation = true;
                })
                .UseOpenTelemetry(loggerFactory, Telemetry.GenAiSourceName, otel => otel.EnableSensitiveData = captureContent)
                .Use(inner => new UsageTrackingChatClient(inner, model, options.Pricing.GetValueOrDefault(model)))
                .Build(sp);

            var primary = Build(options.Model!);

            // Fallback wraps whole agent loops, never a single round: switching models mid-loop loses the
            // primary's reasoning context, and the fallback then re-fetches every tool from scratch.
            return string.IsNullOrWhiteSpace(options.FallbackModel)
                ? primary
                : new FallbackChatClient(
                    primary,
                    Build(options.FallbackModel),
                    sp.GetRequiredService<ILogger<FallbackChatClient>>());
        });

        services.AddEmbeddingGenerator(sp =>
        {
            var options = sp.GetRequiredService<IOptions<LlmOptions>>().Value;
            return options.Provider == LlmProvider.Gemini
                ? CreateGeminiClient(options).AsIEmbeddingGenerator(options.EmbeddingModel!, LlmOptions.EmbeddingDimensions)
                : CreateOpenAIClient(options).GetEmbeddingClient(options.EmbeddingModel).AsIEmbeddingGenerator(LlmOptions.EmbeddingDimensions);
        })
        .UseOpenTelemetry(sourceName: Telemetry.GenAiSourceName);

        return services;
    }

    // Returns a function that creates an IChatClient for a given model name on the configured provider.
    private static Func<string, IChatClient> CreateClientFactory(LlmOptions options)
    {
        if (options.Provider == LlmProvider.Gemini)
        {
            var gemini = CreateGeminiClient(options);
            return model => gemini.AsIChatClient(model);
        }

        var openAI = CreateOpenAIClient(options);
        return model => openAI.GetChatClient(model).AsIChatClient();
    }

    // SDK default is 5 attempts with up to 60s waits; fail fast so the fallback model can take over.
    private static Google.GenAI.Client CreateGeminiClient(LlmOptions options) => new(
        apiKey: options.ApiKey,
        httpOptions: new Google.GenAI.Types.HttpOptions
        {
            Timeout = 45_000,
            RetryOptions = new Google.GenAI.Types.HttpRetryOptions { Attempts = 2, MaxDelay = 4 },
        });

    private static OpenAIClient CreateOpenAIClient(LlmOptions options)
    {
        var clientOptions = new OpenAIClientOptions { Endpoint = options.Endpoint };

        // No key => keyless Entra ID auth (az login locally, managed identity in Azure); Azure only.
#pragma warning disable OPENAI001 // AuthenticationPolicy ctor is marked experimental.
        return string.IsNullOrWhiteSpace(options.ApiKey)
            ? new OpenAIClient(new BearerTokenPolicy(new DefaultAzureCredential(), AzureCognitiveServicesScope), clientOptions)
            : new OpenAIClient(new ApiKeyCredential(options.ApiKey), clientOptions);
#pragma warning restore OPENAI001
    }
}
