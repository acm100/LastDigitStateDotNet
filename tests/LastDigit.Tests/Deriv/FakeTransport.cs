using System.Collections.Concurrent;
using System.Threading.Channels;
using LastDigit.Deriv.Transport;

namespace LastDigit.Tests.Deriv;

/// <summary>Plays the Deriv server: tests push messages in and read what the feed sent.</summary>
internal sealed class FakeTransport : IDerivTransport
{
    private readonly Channel<string> _incoming = Channel.CreateUnbounded<string>();

    public bool FailOnConnect { get; init; }

    public bool IsConnected { get; private set; }

    public Uri? ConnectedTo { get; private set; }

    public bool IsDisposed { get; private set; }

    public ConcurrentQueue<string> Sent { get; } = new();

    public Task ConnectAsync(Uri endpoint, CancellationToken cancellationToken)
    {
        if (FailOnConnect)
            throw new IOException("Simulated connection failure.");
        IsConnected = true;
        ConnectedTo = endpoint;
        return Task.CompletedTask;
    }

    public Task SendAsync(string message, CancellationToken cancellationToken)
    {
        Sent.Enqueue(message);
        return Task.CompletedTask;
    }

    public async Task<string?> ReceiveAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _incoming.Reader.ReadAsync(cancellationToken);
        }
        catch (ChannelClosedException)
        {
            return null;
        }
    }

    public void ServerSends(string json) => _incoming.Writer.TryWrite(json);

    public void ServerCloses() => _incoming.Writer.TryComplete();

    public bool HasSent(string fragment) => Sent.Any(m => m.Contains(fragment, StringComparison.Ordinal));

    public ValueTask DisposeAsync()
    {
        IsDisposed = true;
        _incoming.Writer.TryComplete();
        return ValueTask.CompletedTask;
    }
}

/// <summary>Hands out a new <see cref="FakeTransport"/> per connection attempt and remembers them.</summary>
internal sealed class FakeTransportFactory : IDerivTransportFactory
{
    private readonly ConcurrentQueue<FakeTransport> _created = new();
    private readonly Queue<Func<FakeTransport>> _scripted = new();

    public IReadOnlyList<FakeTransport> Created => [.. _created];

    public FakeTransport Latest => _created.Last();

    /// <summary>Makes the next connection attempt use a specific transport (e.g. one that fails).</summary>
    public void Next(Func<FakeTransport> create)
    {
        lock (_scripted) _scripted.Enqueue(create);
    }

    public IDerivTransport Create()
    {
        FakeTransport transport;
        lock (_scripted) transport = _scripted.Count > 0 ? _scripted.Dequeue()() : new FakeTransport();
        _created.Enqueue(transport);
        return transport;
    }
}
