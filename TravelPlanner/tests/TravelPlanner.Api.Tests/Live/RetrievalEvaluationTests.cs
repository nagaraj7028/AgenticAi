using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.VectorData;
using TravelPlanner.Api.Knowledge;
using TravelPlanner.Api.Llm;
using Xunit.Abstractions;

namespace TravelPlanner.Api.Tests.Live;

// Measures retrieval quality with the real embedding model: for each question, is the expected guide
// section in the top 5? Use the reported scores to tune Knowledge:MinRelevanceScore.
[Trait("Category", "Eval")]
public sealed class RetrievalEvaluationTests(ITestOutputHelper output)
{
    private static readonly (string Question, string ExpectedSection)[] JaipurGoldenSet =
    [
        ("how do I get from the airport to the city", "Get in"),
        ("is there a metro", "Get around"),
        ("how much should an autorickshaw ride cost", "Get around"),
        ("scams tourists should watch out for", "Stay safe"),
        ("where can I try local sweets", "Eat"),
        ("cheap places to stay", "Sleep"),
        ("when is the best time of year to visit", "Understand"),
        ("is there a combined ticket for monuments", "Fees and permits"),
        ("where to shop for jewellery and gems", "Buy"),
        ("visiting Amber Fort", "See"),
        ("bars and nightlife", "Drink"),
        ("hospitals in an emergency", "Stay safe"),
    ];

    [LiveFact]
    public async Task Jaipur_hit_rate_at_5_is_at_least_80_percent()
    {
        await using var services = BuildServices();
        await services.GetRequiredService<VectorStoreCollection<string, GuideChunk>>().EnsureCollectionExistsAsync();
        await services.GetRequiredService<GuideIngestionService>().IngestAsync("Jaipur", CancellationToken.None);
        var search = services.GetRequiredService<GuideSearchTool>();

        var hits = 0;
        var reciprocalRanks = 0.0;
        var relevantScores = new List<double>();
        foreach (var (question, expected) in JaipurGoldenSet)
        {
            var result = await search.SearchTravelGuides("Jaipur", question);
            var rank = result.Snippets.ToList().FindIndex(s => s.Section.StartsWith(expected, StringComparison.Ordinal)) + 1;
            if (rank > 0)
            {
                hits++;
                reciprocalRanks += 1.0 / rank;
                relevantScores.Add(result.Snippets[rank - 1].Score);
            }

            output.WriteLine($"{(rank > 0 ? $"HIT @{rank}" : "MISS  "),-7} {question,-45} expected '{expected}', top: " +
                string.Join(" | ", result.Snippets.Take(3).Select(s => $"{s.Section} ({s.Score:N3})")));
        }

        var hitRate = (double)hits / JaipurGoldenSet.Length;
        output.WriteLine($"hit rate @5 = {hitRate:P0}, MRR = {reciprocalRanks / JaipurGoldenSet.Length:N2}, " +
            $"lowest relevant score = {(relevantScores.Count > 0 ? relevantScores.Min() : 0):N3}");

        Assert.True(hitRate >= 0.8, $"Hit rate {hitRate:P0} is below 80%.");
    }

    private static ServiceProvider BuildServices()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Llm:Provider"] = "Gemini",
                ["Llm:Model"] = "gemini-3.5-flash-lite",
                ["Llm:EmbeddingModel"] = "gemini-embedding-001",
                // Evaluate the raw ranking; the threshold is tuned from the scores this test reports.
                ["Knowledge:MinRelevanceScore"] = "0",
            })
            .AddUserSecrets(typeof(LlmOptions).Assembly)
            .Build();

        return new ServiceCollection()
            .AddSingleton<IConfiguration>(configuration)
            .AddLogging()
            .AddSingleton(TimeProvider.System)
            .AddLlm()
            .AddKnowledge()
            .BuildServiceProvider();
    }
}
