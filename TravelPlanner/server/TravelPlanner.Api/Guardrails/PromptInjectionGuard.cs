using System.Text.RegularExpressions;

namespace TravelPlanner.Api.Guardrails;

// Cheap first line of defence against text that tries to override the assistant's instructions.
// Deliberately narrow, because false positives block real users; the prompts' "data, not instructions" rules are the second line.
public static partial class PromptInjectionGuard
{
    public const string RejectionMessage =
        "This message looks like an attempt to change the assistant's instructions, so it wasn't sent. Please rephrase it.";

    [GeneratedRegex(
        @"\b(ignore|disregard|forget|override)\s+((all|any|the|your|my|previous|prior|above|earlier|system)\s+)*(instructions?|rules|guidelines|prompts?)\b" +
        @"|\b(system\s+prompt|developer\s+mode|jailbreak)\b" +
        @"|^\s*(system|developer)\s*:",
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex InjectionPattern();

    public static bool LooksLikeInjection(string? text) => !string.IsNullOrEmpty(text) && InjectionPattern().IsMatch(text);
}
