namespace TravelPlanner.Api.Knowledge;

public sealed record GuideDocument(string Title, string Url, string Text, long RevisionId);

// Fetches travel guides from Wikivoyage (CC BY-SA) as plain text with "== Heading ==" section markers.
public sealed class WikivoyageClient(IHttpClientFactory httpClientFactory)
{
    public const string HttpClientName = "wikivoyage";

    private const string BaseQuery = "w/api.php?action=query&inprop=url&redirects=1&format=json&formatversion=2";

    public async Task<GuideDocument?> GetAsync(string destination, CancellationToken cancellationToken)
    {
        var page = await QueryAsync($"{BaseQuery}&prop=extracts|info&explaintext=1&exsectionformat=wiki", destination, cancellationToken);
        return page is null || string.IsNullOrWhiteSpace(page.Extract)
            ? null
            : new GuideDocument(page.Title, page.FullUrl ?? "", page.Extract, page.LastRevId);
    }

    // Cheap check (no page text) used to skip re-ingesting guides that haven't been edited.
    public async Task<long?> GetRevisionAsync(string destination, CancellationToken cancellationToken) =>
        (await QueryAsync($"{BaseQuery}&prop=info", destination, cancellationToken))?.LastRevId;

    private async Task<Page?> QueryAsync(string query, string destination, CancellationToken cancellationToken)
    {
        var client = httpClientFactory.CreateClient(HttpClientName);
        var response = await client.GetFromJsonAsync<QueryResponse>(
            $"{query}&titles={Uri.EscapeDataString(destination.Trim())}", cancellationToken);

        var page = response?.Query?.Pages?.FirstOrDefault();
        return page is null || page.Missing ? null : page;
    }

    private sealed record QueryResponse(QueryResult? Query);

    private sealed record QueryResult(List<Page>? Pages);

    private sealed record Page(string Title, string? Extract, string? FullUrl, long LastRevId, bool Missing);
}
