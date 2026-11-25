using System.Text.RegularExpressions;

namespace TravelPlanner.Api.Guardrails;

// Removes personal identifiers before text is stored, logged or sent to the model: the planner never needs them.
// Pattern-based, so it catches common formats only; production systems add an NER-based PII service on top.
public static partial class PiiRedactor
{
    public const string Email = "[email removed]";
    public const string Card = "[card number removed]";
    public const string IdNumber = "[ID number removed]";
    public const string Phone = "[phone number removed]";

    [GeneratedRegex(@"\b[\w.+-]+@[\w-]+(\.[\w-]+)+\b")]
    private static partial Regex EmailPattern();

    [GeneratedRegex(@"(?<!\d[ -]?)(?:\d[ -]?){12,18}\d(?![ -]?\d)")]
    private static partial Regex CardPattern();

    // Aadhaar (12 digits, first 2-9), PAN (ABCDE1234F), Indian passport (A1234567), or any number labelled as a passport.
    // Digit patterns must not start or end inside a longer run of digits (e.g. a 16-digit booking reference).
    [GeneratedRegex(@"(?<!\d[ -]?)[2-9]\d{3}[ -]?\d{4}[ -]?\d{4}(?![ -]?\d)|\b[A-Z]{5}\d{4}[A-Z]\b|\b[A-Z]\d{7}\b|(?<=\bpassport\s*(?:no\.?|number|#)?\s*[:-]?\s*)(?=[A-Z]*\d)[A-Z0-9]{6,9}\b", RegexOptions.IgnoreCase)]
    private static partial Regex IdPattern();

    // 10-13 digits with optional + country code and separators, e.g. +91 98765 43210.
    [GeneratedRegex(@"(?<![\w+]|\d[ -])\+?(?:\d[ -]?){9,12}\d(?![ -]?\d)(?!\w)")]
    private static partial Regex PhonePattern();

    public static string Redact(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        text = EmailPattern().Replace(text, Email);
        text = CardPattern().Replace(text, m => PassesLuhn(m.Value) ? Card : m.Value);
        text = IdPattern().Replace(text, IdNumber);
        return PhonePattern().Replace(text, Phone);
    }

    // Card numbers carry a Luhn checksum; other long numbers (prices, booking refs) usually don't, so they're kept.
    private static bool PassesLuhn(string value)
    {
        var digits = value.Where(char.IsAsciiDigit).Select(c => c - '0').ToArray();
        if (digits.Length is < 13 or > 19)
        {
            return false;
        }

        var sum = 0;
        for (var i = 0; i < digits.Length; i++)
        {
            var d = digits[digits.Length - 1 - i];
            if (i % 2 == 1)
            {
                d = d * 2 > 9 ? d * 2 - 9 : d * 2;
            }

            sum += d;
        }

        return sum % 10 == 0;
    }
}
