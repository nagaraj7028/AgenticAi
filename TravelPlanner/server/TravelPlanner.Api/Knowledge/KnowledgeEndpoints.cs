using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http.HttpResults;

namespace TravelPlanner.Api.Knowledge;

public sealed record IngestRequest([Required, StringLength(100, MinimumLength = 2)] string Destination);

public static class KnowledgeEndpoints
{
    // Admin/debug endpoints. Only mapped in Development until the API has authentication.
    public static IEndpointRouteBuilder MapKnowledgeEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/admin/guides/ingest", IngestAsync);
        app.MapGet("/api/admin/guides/search", SearchAsync);
        return app;
    }

    private static async Task<Results<Ok<IngestionResult>, NotFound<string>>> IngestAsync(
        IngestRequest request,
        GuideIngestionService ingestion,
        CancellationToken cancellationToken,
        bool force = false)
    {
        var result = await ingestion.IngestAsync(request.Destination, cancellationToken, force);
        return result is null
            ? TypedResults.NotFound($"No Wikivoyage guide found for '{request.Destination}'.")
            : TypedResults.Ok(result);
    }

    // Lets you inspect retrieval quality directly, without involving the model.
    private static async Task<Ok<GuideSearchResult>> SearchAsync(
        [Required] string destination,
        [Required] string q,
        GuideSearchTool search,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await search.SearchTravelGuides(destination, q, cancellationToken));
}
