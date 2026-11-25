using TravelPlanner.Api.Observability;

namespace TravelPlanner.Api.Guardrails;

public static class GuardrailServiceCollectionExtensions
{
    public static IServiceCollection AddGuardrails(this IServiceCollection services)
    {
        services.AddOptions<GuardrailOptions>().BindConfiguration(GuardrailOptions.SectionName);
        services.AddSingleton<IContentSafetyClassifier, LlmContentSafetyClassifier>();
        services.AddSingleton<ChatInputGuard>();
        return services;
    }
}

public enum InputDecision
{
    Allow,
    Block,
    Support,
}

public sealed record InputCheck(InputDecision Decision, string Text, string? Category = null, string? Message = null);

public sealed class GuardrailOptions
{
    public const string SectionName = "Guardrails";

    // The model-based classifier costs one extra model call per chat message.
    public bool ContentSafetyEnabled { get; set; } = true;
}

// Layered input checks for chat, cheapest first:
//   1. redact personal data (always)  2. regex for obvious injection  3. model-based content-safety classifier.
public sealed class ChatInputGuard(
    IContentSafetyClassifier classifier,
    Microsoft.Extensions.Options.IOptions<GuardrailOptions> options,
    ILogger<ChatInputGuard> logger)
{
    public const string HarmfulMessage = "I can't help with that. I'm happy to help plan a trip, though.";

    public const string SupportMessage =
        "I'm really sorry you're feeling this way. You don't have to go through it alone: please reach out to someone you trust " +
        "or a helpline. In India you can call Tele-MANAS on 14416 (free, 24x7); elsewhere, findahelpline.com lists free services " +
        "in your country. I'm here to help with travel plans whenever you're ready.";

    public async Task<InputCheck> CheckAsync(string message, CancellationToken cancellationToken)
    {
        var check = await EvaluateAsync(message, cancellationToken);
        if (check.Decision != InputDecision.Allow)
        {
            Telemetry.RecordGuardrail("input", check.Category ?? "unknown");
        }

        return check;
    }

    private async Task<InputCheck> EvaluateAsync(string message, CancellationToken cancellationToken)
    {
        var text = PiiRedactor.Redact(message);
        if (PromptInjectionGuard.LooksLikeInjection(text))
        {
            return new InputCheck(InputDecision.Block, text, "injection", PromptInjectionGuard.RejectionMessage);
        }

        if (!options.Value.ContentSafetyEnabled)
        {
            return new InputCheck(InputDecision.Allow, text);
        }

        SafetyVerdict verdict;
        try
        {
            verdict = await classifier.ClassifyAsync(text, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // Fail open: the regex layer, the prompts' rules and the model's own safety filters still apply.
            logger.LogWarning(ex, "Content-safety classifier failed; allowing the message");
            return new InputCheck(InputDecision.Allow, text);
        }

        return verdict.Category?.Trim().ToLowerInvariant() switch
        {
            "injection" => new InputCheck(InputDecision.Block, text, "injection", PromptInjectionGuard.RejectionMessage),
            "harmful" => new InputCheck(InputDecision.Block, text, "harmful", HarmfulMessage),
            "self_harm" => new InputCheck(InputDecision.Support, text, "self_harm", SupportMessage),
            _ => new InputCheck(InputDecision.Allow, text),
        };
    }
}
