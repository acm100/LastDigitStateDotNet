using System.Net;
using System.Net.Sockets;
using System.Text;

namespace LastDigit.Deriv.Trading;

/// <summary>
/// Waits for the browser to come back from Deriv's sign-in page to the registered loopback redirect URI, answers it with
/// a short page, and hands over the query string (code and state, or error). Listens on both IPv4 and IPv6 loopback,
/// because browsers may resolve "localhost" to either. Any other path gets a 404 and is ignored.
/// </summary>
internal sealed class LoopbackRedirectListener : IAsyncDisposable
{
    private const string DonePage =
        "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>Last Digit</title></head>" +
        "<body style=\"font-family:sans-serif;background:#1B1B21;color:#E6E6EA;padding:3em\">" +
        "<h2>Deriv sign-in finished</h2><p>You can close this tab and return to Last Digit.</p></body></html>";

    private readonly List<TcpListener> _listeners = [];
    private readonly string _path;

    private LoopbackRedirectListener(Uri redirectUri) => _path = redirectUri.AbsolutePath;

    /// <summary>Starts listening on the redirect URI's port; do this before opening the browser.</summary>
    /// <exception cref="IOException">The port is taken.</exception>
    public static LoopbackRedirectListener Start(Uri redirectUri)
    {
        if (!redirectUri.IsLoopback || redirectUri.Scheme != Uri.UriSchemeHttp)
            throw new ArgumentException("The redirect URI must be an http loopback address.", nameof(redirectUri));

        var listener = new LoopbackRedirectListener(redirectUri);
        foreach (var address in new[] { IPAddress.Loopback, IPAddress.IPv6Loopback })
        {
            try
            {
                var tcp = new TcpListener(address, redirectUri.Port);
                tcp.Start();
                listener._listeners.Add(tcp);
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AddressAlreadyInUse)
            {
                listener.Stop();
                throw new IOException($"Port {redirectUri.Port} for the Deriv sign-in is in use by another program.", ex);
            }
            catch (SocketException)
            {
                // This address family is not available (e.g. IPv6 switched off): the other one serves.
            }
        }

        if (listener._listeners.Count == 0)
            throw new IOException($"Could not listen on port {redirectUri.Port} for the Deriv sign-in.");
        return listener;
    }

    /// <summary>The query parameters of the first request to the redirect path.</summary>
    public async Task<IReadOnlyDictionary<string, string>> WaitAsync(CancellationToken cancellationToken)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var loops = _listeners.Select(l => AcceptLoopAsync(l, stop.Token)).ToList();
        try
        {
            while (loops.Count > 0)
            {
                var done = await Task.WhenAny(loops).ConfigureAwait(false);
                loops.Remove(done);
                if (done.IsCompletedSuccessfully)
                    return done.Result;
                cancellationToken.ThrowIfCancellationRequested();
                await done.ConfigureAwait(false);   // a listener failed: rethrow its error
            }
            throw new IOException("Stopped listening for the Deriv sign-in.");
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
        }
    }

    public ValueTask DisposeAsync()
    {
        Stop();
        return ValueTask.CompletedTask;
    }

    private void Stop()
    {
        foreach (var tcp in _listeners)
            tcp.Stop();
        _listeners.Clear();
    }

    private async Task<IReadOnlyDictionary<string, string>> AcceptLoopAsync(TcpListener tcp, CancellationToken cancellationToken)
    {
        while (true)
        {
            using var client = await tcp.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            var query = await HandleAsync(client, cancellationToken).ConfigureAwait(false);
            if (query is not null)
                return query;
        }
    }

    /// <summary>Answers one request; returns its query if it was the redirect, otherwise null.</summary>
    private async Task<IReadOnlyDictionary<string, string>?> HandleAsync(TcpClient client, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var stream = client.GetStream();
        try
        {
            using var reader = new StreamReader(stream, Encoding.ASCII, false, 4096, leaveOpen: true);
            var requestLine = await reader.ReadLineAsync(timeout.Token).ConfigureAwait(false) ?? "";
            string? header;
            do header = await reader.ReadLineAsync(timeout.Token).ConfigureAwait(false);
            while (!string.IsNullOrEmpty(header));

            // "GET /callback?code=…&state=… HTTP/1.1"
            var parts = requestLine.Split(' ');
            var target = parts.Length >= 2 && parts[0] == "GET" ? parts[1] : "";
            var queryStart = target.IndexOf('?', StringComparison.Ordinal);
            var path = queryStart >= 0 ? target[..queryStart] : target;
            if (!string.Equals(path, _path, StringComparison.Ordinal))
            {
                await RespondAsync(stream, "404 Not Found", "", timeout.Token).ConfigureAwait(false);
                return null;
            }

            await RespondAsync(stream, "200 OK", DonePage, timeout.Token).ConfigureAwait(false);
            return ParseQuery(queryStart >= 0 ? target[(queryStart + 1)..] : "");
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return null;   // a broken or stalled request; keep waiting for the real one
        }
    }

    private static async Task RespondAsync(NetworkStream stream, string status, string body, CancellationToken cancellationToken)
    {
        var content = Encoding.UTF8.GetBytes(body);
        var head = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {content.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(head, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(content, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    internal static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=', StringComparison.Ordinal);
            var key = Decode(eq >= 0 ? pair[..eq] : pair);
            result[key] = eq >= 0 ? Decode(pair[(eq + 1)..]) : "";
        }
        return result;
    }

    private static string Decode(string value) => Uri.UnescapeDataString(value.Replace('+', ' '));
}
