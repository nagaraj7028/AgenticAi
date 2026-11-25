using TravelPlanner.Api.Knowledge;
using TravelPlanner.Api.Tests.Fakes;

namespace TravelPlanner.Api.Tests.Knowledge;

public class GuideChunkerTests
{
    [Fact]
    public void Splits_by_section_and_keeps_the_heading_path()
    {
        var chunks = GuideChunker.Split(TestKnowledge.JaipurGuide);

        Assert.Equal(
            ["Introduction", "Get around > By metro", "Get around > By autorickshaw", "Stay safe > The gem scam"],
            chunks.Select(c => c.Section));
    }

    [Fact]
    public void Skips_sections_that_point_elsewhere()
    {
        Assert.DoesNotContain(GuideChunker.Split(TestKnowledge.JaipurGuide), c => c.Section.StartsWith("Go next"));
    }

    [Fact]
    public void Long_sections_are_split_into_overlapping_chunks_within_the_size_limit()
    {
        var sentences = Enumerable.Range(1, 80).Select(i => $"Sentence number {i} describes a useful travel fact.");
        var chunks = GuideChunker.Split($"== See ==\n{string.Join(' ', sentences)}");

        Assert.True(chunks.Count > 1);
        Assert.All(chunks, c => Assert.True(c.Text.Length <= GuideChunker.MaxChunkChars));

        // The start of each chunk repeats the end of the previous one, so no fact is cut in half.
        for (var i = 1; i < chunks.Count; i++)
        {
            var overlap = chunks[i].Text[..40];
            Assert.Contains(overlap, chunks[i - 1].Text);
        }
    }

    [Fact]
    public void Ignores_sections_too_short_to_be_useful()
    {
        Assert.Empty(GuideChunker.Split("== Talk ==\nHindi.\n== Eat ==\nTry it."));
    }
}
