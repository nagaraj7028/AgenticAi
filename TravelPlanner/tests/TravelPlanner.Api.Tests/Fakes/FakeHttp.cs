using System.Net;
using System.Text;

namespace TravelPlanner.Api.Tests.Fakes;

// Serves canned responses by URL path prefix and records requests, so tool tests never hit the internet.
public sealed class FakeHttpMessageHandler : HttpMessageHandler
{
    private readonly List<(string PathPrefix, HttpStatusCode Status, string Body)> _routes = [];

    public List<Uri> Requests { get; } = [];

    // Most recently added route wins, so a test can change a response mid-test.
    public FakeHttpMessageHandler Respond(string pathPrefix, string json, HttpStatusCode status = HttpStatusCode.OK)
    {
        _routes.Insert(0, (pathPrefix, status, json));
        return this;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request.RequestUri!);
        var route = _routes.FirstOrDefault(r => request.RequestUri!.AbsolutePath.StartsWith(r.PathPrefix, StringComparison.Ordinal));

        var response = route.PathPrefix is null
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : new HttpResponseMessage(route.Status) { Content = new StringContent(route.Body, Encoding.UTF8, "application/json") };

        return Task.FromResult(response);
    }
}

public sealed class FakeHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => new(handler, disposeHandler: false) { BaseAddress = new Uri("https://fake.test/") };
}
