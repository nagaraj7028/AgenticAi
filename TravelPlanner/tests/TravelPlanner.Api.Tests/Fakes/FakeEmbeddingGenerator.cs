using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;

namespace TravelPlanner.Api.Tests.Fakes;

// Deterministic bag-of-words "embedding": texts sharing words get similar vectors. Good enough to test
// retrieval plumbing (filtering, ranking, idempotency) without calling a real embedding model.
public sealed partial class FakeEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    private const int Dimensions = 768;

    public List<string> EmbeddedTexts { get; } = [];

    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var texts = values.ToList();
        EmbeddedTexts.AddRange(texts);
        return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(texts.Select(t => new Embedding<float>(Vectorize(t)))));
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }

    private static float[] Vectorize(string text)
    {
        var vector = new float[Dimensions];
        foreach (Match word in Word().Matches(text.ToLowerInvariant()))
        {
            vector[(int)(Api.Tools.StableHash.Of(word.Value) % Dimensions)] += 1;
        }

        var norm = MathF.Sqrt(vector.Sum(v => v * v));
        return norm == 0 ? vector : [.. vector.Select(v => v / norm)];
    }

    [GeneratedRegex(@"[a-z]{4,}")]
    private static partial Regex Word();
}
