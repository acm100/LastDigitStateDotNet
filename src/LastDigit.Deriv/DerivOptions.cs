namespace LastDigit.Deriv;

/// <summary>Settings for the Deriv tick feed. See docs/adr/0002 for the endpoint choice.</summary>
public sealed class DerivOptions
{
    /// <summary>Deriv's public (no login, no app ID) WebSocket endpoint.</summary>
    public Uri Endpoint { get; set; } = new("wss://api.derivws.com/trading/v1/options/ws/public");

    /// <summary>How many recent ticks to load on start, reconnect and symbol switch.</summary>
    public int HistoryCount { get; set; } = 1000;

    /// <summary>Only symbols of this Deriv submarket are offered (the Volatility indices).</summary>
    public string Submarket { get; set; } = "random_index";

    /// <summary>Keep-alive interval; Deriv closes idle connections.</summary>
    public TimeSpan PingInterval { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>If nothing at all arrives for this long (ticks or pongs), the connection is treated as dead.</summary>
    public TimeSpan SilenceTimeout { get; set; } = TimeSpan.FromSeconds(65);

    /// <summary>Wait before each reconnect attempt; the last value repeats indefinitely.</summary>
    public IReadOnlyList<TimeSpan> ReconnectDelays { get; set; } =
        [.. new[] { 1, 2, 4, 8, 16, 30 }.Select(s => TimeSpan.FromSeconds(s))];

    /// <summary>Time limit for one-off requests such as the symbol list.</summary>
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(15);
}
