using TravelPlanner.Api.Knowledge;
using TravelPlanner.Api.Tests.Fakes;

namespace TravelPlanner.Api.Tests.Knowledge;

public class GuideIngestionTests
{
    [Fact]
    public async Task Stores_chunks_with_metadata()
    {
        var knowledge = new TestKnowledge();

        var result = await knowledge.IngestAsync();

        Assert.Equal((4, 4, 0), (result.Chunks, result.Embedded, result.Unchanged));
        var stored = await knowledge.Collection.GetAsync(c => c.Destination == "jaipur", top: 10).ToListAsync();
        var metro = Assert.Single(stored, c => c.Section == "Get around > By metro");
        Assert.Equal("https://en.wikivoyage.org/wiki/Jaipur#Get_around", metro.SourceUrl);
        Assert.StartsWith("jaipur-", metro.Id);
    }

    [Fact]
    public async Task Re_ingesting_unchanged_content_embeds_nothing()
    {
        var knowledge = new TestKnowledge();
        await knowledge.IngestAsync();
        var embeddedBefore = knowledge.Embedder.EmbeddedTexts.Count;

        var second = await knowledge.IngestAsync();

        Assert.Equal((0, 4, 0), (second.Embedded, second.Unchanged, second.Removed));
        Assert.Equal(embeddedBefore, knowledge.Embedder.EmbeddedTexts.Count);
    }

    [Fact]
    public async Task Same_revision_is_skipped_without_downloading_the_guide()
    {
        var knowledge = new TestKnowledge();
        await knowledge.IngestAsync(revision: 7);
        var edited = TestKnowledge.JaipurGuide.Replace("5 and 25", "10 and 40");

        var result = await knowledge.IngestAsync(text: edited, revision: 7);

        Assert.True(result.UpToDate);
        var stored = await knowledge.Collection.GetAsync(c => c.Destination == "jaipur", top: 10).ToListAsync();
        Assert.DoesNotContain(stored, c => c.Text.Contains("10 and 40"));
    }

    [Fact]
    public async Task Force_re_ingests_even_when_the_revision_is_unchanged()
    {
        var knowledge = new TestKnowledge();
        await knowledge.IngestAsync(revision: 7);
        var edited = TestKnowledge.JaipurGuide.Replace("5 and 25", "10 and 40");

        var result = await knowledge.IngestAsync(text: edited, revision: 7, force: true);

        Assert.Equal((false, 1, 1), (result.UpToDate, result.Embedded, result.Removed));
    }

    [Fact]
    public async Task New_revision_updates_every_chunk_but_only_embeds_changed_text()
    {
        var knowledge = new TestKnowledge();
        await knowledge.IngestAsync(revision: 1);
        var embeddedBefore = knowledge.Embedder.EmbeddedTexts.Count;

        await knowledge.IngestAsync(revision: 2);

        var stored = await knowledge.Collection.GetAsync(c => c.Destination == "jaipur", top: 10).ToListAsync();
        Assert.All(stored, c => Assert.Equal(2, c.RevisionId));
        Assert.Equal(embeddedBefore, knowledge.Embedder.EmbeddedTexts.Count);
    }

    [Fact]
    public async Task Changed_section_is_re_embedded_and_its_old_version_removed()
    {
        var knowledge = new TestKnowledge();
        await knowledge.IngestAsync(revision: 1);

        var updated = TestKnowledge.JaipurGuide.Replace("between 5 and 25 rupees", "between 10 and 40 rupees");
        var result = await knowledge.IngestAsync(text: updated, revision: 2);

        Assert.Equal((1, 3, 1), (result.Embedded, result.Unchanged, result.Removed));
        var stored = await knowledge.Collection.GetAsync(c => c.Destination == "jaipur", top: 10).ToListAsync();
        Assert.Equal(4, stored.Count);
        Assert.Contains(stored, c => c.Text.Contains("10 and 40"));
    }

    [Fact]
    public async Task Unknown_destination_returns_null()
    {
        var knowledge = new TestKnowledge();
        knowledge.Http.Respond("/w/api.php", """{"query":{"pages":[{"ns":0,"title":"Xyzzy","missing":true}]}}""");

        Assert.Null(await knowledge.Ingestion.IngestAsync("Xyzzy", CancellationToken.None));
    }
}

public class GuideSearchToolTests
{
    [Fact]
    public async Task Returns_the_most_relevant_section_first()
    {
        var knowledge = new TestKnowledge();
        await knowledge.IngestAsync();

        var result = await knowledge.Search.SearchTravelGuides("Jaipur", "autorickshaws fare prepaid booth");

        Assert.Equal("Get around > By autorickshaw", result.Snippets[0].Section);
    }

    [Fact]
    public async Task Never_returns_content_from_another_destination()
    {
        var knowledge = new TestKnowledge();
        await knowledge.IngestAsync();

        var result = await knowledge.Search.SearchTravelGuides("Goa", "autorickshaws fare prepaid booth");

        Assert.Empty(result.Snippets);
        Assert.NotNull(result.Note);
    }

    [Fact]
    public async Task Knows_which_destinations_have_a_guide()
    {
        var knowledge = new TestKnowledge();
        await knowledge.IngestAsync();

        Assert.True(await knowledge.Search.HasGuideAsync(" JAIPUR ", CancellationToken.None));
        Assert.False(await knowledge.Search.HasGuideAsync("Goa", CancellationToken.None));
    }
}

public class GuideCitationsTests
{
    [Fact]
    public async Task Keeps_real_citations_and_strips_invented_or_foreign_ones()
    {
        var knowledge = new TestKnowledge();
        await knowledge.IngestAsync();
        var realId = (await knowledge.Search.SearchTravelGuides("Jaipur", "gem scam touts")).Snippets[0].SourceId;
        string[] texts = [$"Avoid gem touts [{realId}]", "Invented fact [jaipur-ffffffffff]"];

        var forJaipur = await knowledge.Citations.ResolveAsync("Jaipur", texts, CancellationToken.None);
        var forGoa = await knowledge.Citations.ResolveAsync("Goa", texts, CancellationToken.None);

        Assert.Equal([realId], forJaipur.Keys);
        Assert.Empty(forGoa);
        Assert.Equal($"Avoid gem touts [{realId}]", GuideCitations.RemoveInvalid(texts[0], forJaipur));
        Assert.Equal("Invented fact", GuideCitations.RemoveInvalid(texts[1], forJaipur));
    }

    [Fact]
    public async Task Handles_several_ids_in_one_bracket()
    {
        var knowledge = new TestKnowledge();
        await knowledge.IngestAsync();
        var realId = (await knowledge.Search.SearchTravelGuides("Jaipur", "gem scam touts")).Snippets[0].SourceId;
        var text = $"Avoid touts [{realId}, jaipur-ffffffffff]";

        var valid = await knowledge.Citations.ResolveAsync("Jaipur", [text], CancellationToken.None);

        Assert.Equal([realId], valid.Keys);
        Assert.Equal($"Avoid touts [{realId}]", GuideCitations.RemoveInvalid(text, valid));
    }
}
