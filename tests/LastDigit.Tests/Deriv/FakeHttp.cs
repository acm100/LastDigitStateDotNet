using System.Collections.Concurrent;
using System.Net;
using System.Text;

namespace LastDigit.Tests.Deriv;

/// <summary>Plays Deriv's REST API and auth server: answers by rule and records every request with its body.</summary>
internal sealed class FakeHttp : HttpMessageHandler
{
    private readonly List<(Func<HttpRequestMessage, bool> Match, Func<HttpResponseMessage> Respond)> _rules = [];

    public ConcurrentQueue<Recorded> Requests { get; } = new();

    public FakeHttp On(HttpMethod method, string pathEnd, HttpStatusCode status, string json)
    {
        lock (_rules)
        {
            _rules.Insert(0, (r => r.Method == method && r.RequestUri!.AbsolutePath.EndsWith(pathEnd, StringComparison.Ordinal),
                () => new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") }));
        }
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Enqueue(new Recorded(request.Method, request.RequestUri!,
            request.Headers.Authorization?.ToString(),
            request.Headers.TryGetValues("Deriv-App-ID", out var ids) ? ids.Single() : null,
            body));
        lock (_rules)
        {
            foreach (var (match, respond) in _rules)
            {
                if (match(request))
                    return respond();
            }
        }
        return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") };
    }

    internal sealed record Recorded(HttpMethod Method, Uri Uri, string? Authorization, string? AppId, string Body);
}
