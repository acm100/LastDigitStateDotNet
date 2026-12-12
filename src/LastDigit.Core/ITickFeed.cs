namespace LastDigit.Core;

/// <summary>A full replacement of the observed history: on start, on reconnect, and after a symbol switch.</summary>
/// <param name="Symbol">The symbol the history belongs to.</param>
/// <param name="Ticks">Recent ticks, any order; the receiver orders and de-duplicates them.</param>
/// <param name="ReceivedAt">Local time the history arrived.</param>
public sealed record HistoryLoaded(Symbol Symbol, IReadOnlyList<Tick> Ticks, DateTimeOffset ReceivedAt);

/// <summary>One live tick.</summary>
/// <param name="Tick">The tick, stamped with its quote time.</param>
/// <param name="ReceivedAt">Local time it arrived; used only to judge whether the feed is live.</param>
public sealed record TickReceived(Tick Tick, DateTimeOffset ReceivedAt);

/// <summary>
/// A source of ticks for one symbol at a time. Defined here and implemented by an adapter (e.g. Deriv),
/// so the domain does not depend on any transport.
/// </summary>
/// <remarks>
/// Implementations reconnect on their own and raise <see cref="HistoryLoaded"/> again after each reconnect.
/// Events may be raised on any thread; consumers marshal to their own thread.
/// </remarks>
public interface ITickFeed : IAsyncDisposable
{
    event EventHandler<ConnectionState>? ConnectionStateChanged;

    event EventHandler<HistoryLoaded>? HistoryLoaded;

    event EventHandler<TickReceived>? TickReceived;

    ConnectionState State { get; }

    /// <summary>The symbols that can be observed, with their pip sizes.</summary>
    Task<IReadOnlyList<Symbol>> GetSymbolsAsync(CancellationToken cancellationToken);

    /// <summary>Starts observing <paramref name="symbol"/>; returns once the first attempt has begun.</summary>
    Task StartAsync(Symbol symbol, CancellationToken cancellationToken);

    /// <summary>Stops the current symbol's stream and starts observing <paramref name="symbol"/>.</summary>
    Task SwitchSymbolAsync(Symbol symbol, CancellationToken cancellationToken);
}
