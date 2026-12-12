namespace LastDigit.Core;

/// <summary>Whether ticks are currently arriving from Deriv, as shown by the status bulb.</summary>
public enum FeedStatus
{
    /// <summary>Green: streaming, and a tick arrived recently.</summary>
    Live,
    /// <summary>Amber: connecting, loading history, or quiet for too long.</summary>
    Waiting,
    /// <summary>Red: disconnected or failed; reconnecting.</summary>
    Down,
}

/// <summary>The transport-level state a tick feed reports.</summary>
public enum ConnectionState
{
    Connecting,
    LoadingHistory,
    Streaming,
    Disconnected,
}

/// <summary>Derives the <see cref="FeedStatus"/> from the connection state and when the last tick was received.</summary>
public static class FeedStatusRule
{
    /// <summary>A streaming feed with no tick received for longer than this counts as waiting.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(5);

    /// <param name="state">Current connection state.</param>
    /// <param name="lastTickReceivedAt">Local time the last tick arrived (not its quote time); null if none yet.</param>
    /// <param name="now">Current local time.</param>
    public static FeedStatus Evaluate(ConnectionState state, DateTimeOffset? lastTickReceivedAt, DateTimeOffset now) =>
        state switch
        {
            ConnectionState.Disconnected => FeedStatus.Down,
            ConnectionState.Streaming when lastTickReceivedAt is { } at && now - at <= StaleAfter => FeedStatus.Live,
            _ => FeedStatus.Waiting,
        };
}
