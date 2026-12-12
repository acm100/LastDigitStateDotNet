namespace LastDigit.Deriv.Transport;

/// <summary>A text-message connection to Deriv. Abstracted so the feed logic can be tested without a network.</summary>
public interface IDerivTransport : IAsyncDisposable
{
    Task ConnectAsync(Uri endpoint, CancellationToken cancellationToken);

    /// <summary>Sends one JSON message. Callers must not send concurrently.</summary>
    Task SendAsync(string message, CancellationToken cancellationToken);

    /// <summary>Receives the next whole JSON message, or null when the server closed the connection.</summary>
    Task<string?> ReceiveAsync(CancellationToken cancellationToken);
}

/// <summary>Creates a fresh transport for each connection attempt.</summary>
public interface IDerivTransportFactory
{
    IDerivTransport Create();
}
