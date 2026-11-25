using System.Text;
using System.Text.RegularExpressions;

namespace TravelPlanner.Api.Knowledge;

public sealed record ChunkDraft(string Section, string Text);

// Splits a guide by its headings first (so each chunk is about one topic), then splits long sections
// into overlapping pieces so a fact near a boundary appears whole in at least one chunk.
public static partial class GuideChunker
{
    public const int MaxChunkChars = 1500;
    public const int OverlapChars = 200;
    private const int MinChunkChars = 60;

    // Sections that point elsewhere rather than describing the destination.
    private static readonly HashSet<string> SkippedSections = new(StringComparer.OrdinalIgnoreCase) { "Go next" };

    public static IReadOnlyList<ChunkDraft> Split(string text)
    {
        var chunks = new List<ChunkDraft>();
        var headings = new List<string>();
        var body = new StringBuilder();

        void Flush()
        {
            var section = headings.Count == 0 ? "Introduction" : string.Join(" > ", headings);
            var content = body.ToString().Trim();
            body.Clear();

            if (content.Length >= MinChunkChars && !(headings.Count > 0 && SkippedSections.Contains(headings[0])))
            {
                chunks.AddRange(SplitLong(content).Select(piece => new ChunkDraft(section, piece)));
            }
        }

        foreach (var line in text.Split('\n'))
        {
            var heading = Heading().Match(line.Trim());
            if (!heading.Success)
            {
                body.AppendLine(line);
                continue;
            }

            Flush();
            var level = heading.Groups[1].Value.Length - 2; // "==" is level 0
            if (headings.Count > level)
            {
                headings.RemoveRange(level, headings.Count - level);
            }

            headings.Add(heading.Groups[2].Value.Trim());
        }

        Flush();
        return chunks;
    }

    private static IEnumerable<string> SplitLong(string content)
    {
        if (content.Length <= MaxChunkChars)
        {
            yield return content;
            yield break;
        }

        var start = 0;
        while (start < content.Length)
        {
            var end = Math.Min(start + MaxChunkChars, content.Length);
            if (end < content.Length)
            {
                // Prefer to cut at a paragraph, then a sentence, then a word boundary.
                end = LastBreak(content, start, end);
            }

            yield return content[start..end].Trim();
            if (end >= content.Length)
            {
                yield break;
            }

            var next = Math.Max(end - OverlapChars, start + 1);
            var space = content.IndexOf(' ', next);
            start = space > 0 && space < end ? space + 1 : next;
        }
    }

    private static int LastBreak(string content, int start, int end)
    {
        var minimum = start + MaxChunkChars / 2;
        foreach (var separator in new[] { "\n\n", ". ", " " })
        {
            var index = content.LastIndexOf(separator, end - 1, end - minimum, StringComparison.Ordinal);
            if (index > minimum)
            {
                return index + separator.Length;
            }
        }

        return end;
    }

    [GeneratedRegex(@"^(={2,6})\s*(.+?)\s*\1$")]
    private static partial Regex Heading();
}
