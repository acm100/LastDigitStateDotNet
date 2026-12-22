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

    /// <summary>Most ticks Deriv returns for one <c>ticks_history</c> (2000 on the public endpoint, checked 2026-12-21).</summary>
    public int HistoryPageSize { get; set; } = 2000;

    /// <summary>
    /// Length of each piece a long history download is cut into. 30 minutes holds at most 1800 ticks of a 1-second
    /// index, so one request per piece normally suffices.
    /// </summary>
    public TimeSpan HistoryChunk { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>Time limit for a whole history download, such as a Day History.</summary>
    public TimeSpan DownloadTimeout { get; set; } = TimeSpan.FromSeconds(90);

    // ---- Login and Trade Mode (docs/adr/0003, 0004) -------------------------------------------

    /// <summary>Deriv's OAuth 2.0 authorization page, opened in the system browser.</summary>
    public Uri AuthorizeEndpoint { get; set; } = new("https://auth.deriv.com/oauth2/auth");

    /// <summary>Where the authorization code is exchanged for an access token.</summary>
    public Uri TokenEndpoint { get; set; } = new("https://auth.deriv.com/oauth2/token");

    /// <summary>Base of Deriv's REST API (accounts, one-time passwords).</summary>
    public Uri ApiBase { get; set; } = new("https://api.derivws.com/");

    /// <summary>
    /// Where Deriv sends the browser back after sign-in. Must match the app registration exactly, so the port is fixed;
    /// change it here (and in the registration) if it is taken.
    /// </summary>
    public Uri RedirectUri { get; set; } = new("http://localhost:53682/callback");

    /// <summary>OAuth scopes asked for: trading operations, which include listing accounts.</summary>
    public string Scope { get; set; } = "trade";

    /// <summary>
    /// How long a bought Contract may take to report its result (at most 10 ticks, plus reconnects) before it counts as
    /// unknown, so a lost update can never leave the Strategy waiting forever.
    /// </summary>
    public TimeSpan SettleTimeout { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>How long closing the trade connection waits for bought Contracts to settle.</summary>
    public TimeSpan SettleGrace { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>How long a browser sign-in may take before it counts as cancelled.</summary>
    public TimeSpan SignInTimeout { get; set; } = TimeSpan.FromMinutes(5);
}
