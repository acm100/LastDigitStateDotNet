using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using LastDigit.Core;
using LastDigit.Deriv;
using LastDigit.Deriv.Trading;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LastDigit.Tests.Deriv;

public sealed class DerivTradingGatewayTests
{
    private const string AppId = "12345";
    private const string Token = "ory_at_secret";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeHttp _http = new();
    private readonly FakeBrowser _browser = new();
    private readonly FakeTransportFactory _transports = new();
    private readonly DerivOptions _options = new() { RedirectUri = new Uri($"http://localhost:{FreePort()}/callback") };
    private readonly DerivTradingGateway _gateway;

    public DerivTradingGatewayTests()
    {
        _gateway = new DerivTradingGateway(_options, new HttpClient(_http), _browser, _transports, _time, NullLoggerFactory.Instance);
    }

    private static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    private static Login LoginOf(LoginMethod method = LoginMethod.Browser) => new(AppId, Token, method, null);

    private static readonly Account Demo = new("DOT90001", AccountKind.Demo, "USD", 10000m);

    // ---- sign-in ----------------------------------------------------------------------------

    [Fact]
    public async Task Sign_in_opens_Deriv_in_the_browser_and_exchanges_the_returned_code_with_PKCE()
    {
        _http.On(HttpMethod.Post, "/oauth2/token", HttpStatusCode.OK,
            """{"access_token":"ory_at_new","expires_in":2592000,"token_type":"Bearer"}""");
        _browser.OnOpen = uri => _browser.Redirect(_options.RedirectUri, $"code=the-code&state={Query(uri)["state"]}");

        var login = await _gateway.SignInAsync(AppId, CancellationToken.None);

        Assert.Equal("ory_at_new", login.AccessToken);
        Assert.Equal(LoginMethod.Browser, login.Method);
        Assert.Equal(_time.GetUtcNow().AddDays(30), login.ExpiresAt);

        var opened = Query(Assert.Single(_browser.Opened));
        Assert.Equal("code", opened["response_type"]);
        Assert.Equal(AppId, opened["client_id"]);
        Assert.Equal("trade", opened["scope"]);
        Assert.Equal(_options.RedirectUri.AbsoluteUri, opened["redirect_uri"]);
        Assert.Equal("S256", opened["code_challenge_method"]);

        var exchange = LoopbackQuery(Assert.Single(_http.Requests).Body);
        Assert.Equal("authorization_code", exchange["grant_type"]);
        Assert.Equal("the-code", exchange["code"]);
        var challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(exchange["code_verifier"])))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Assert.Equal(opened["code_challenge"], challenge);
    }

    [Fact]
    public async Task An_answer_with_another_state_is_refused()
    {
        _browser.OnOpen = _ => _browser.Redirect(_options.RedirectUri, "code=the-code&state=forged");

        var ex = await Assert.ThrowsAsync<DerivApiException>(() => _gateway.SignInAsync(AppId, CancellationToken.None));

        Assert.Equal("state_mismatch", ex.Code);
        Assert.Empty(_http.Requests);   // no code exchange
    }

    [Fact]
    public async Task A_refused_sign_in_reports_Deriv_s_reason()
    {
        _browser.OnOpen = uri => _browser.Redirect(_options.RedirectUri,
            $"error=access_denied&error_description=User+cancelled&state={Query(uri)["state"]}");

        var ex = await Assert.ThrowsAsync<DerivApiException>(() => _gateway.SignInAsync(AppId, CancellationToken.None));

        Assert.Equal("access_denied", ex.Code);
        Assert.Contains("User cancelled", ex.Message);
    }

    [Fact]
    public async Task A_sign_in_not_finished_in_five_minutes_times_out()
    {
        var signIn = _gateway.SignInAsync(AppId, CancellationToken.None);
        await Eventually.True(() => _browser.Opened.Count == 1, "the browser opens");

        _time.Advance(TimeSpan.FromMinutes(5));

        await Assert.ThrowsAsync<TimeoutException>(() => signIn);
    }

    [Fact]
    public async Task Cancelling_the_sign_in_frees_the_port_for_the_next_one()
    {
        using var cancel = new CancellationTokenSource();
        var signIn = _gateway.SignInAsync(AppId, cancel.Token);
        await Eventually.True(() => _browser.Opened.Count == 1, "the browser opens");

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => signIn);

        _http.On(HttpMethod.Post, "/oauth2/token", HttpStatusCode.OK, """{"access_token":"again"}""");
        _browser.OnOpen = uri => _browser.Redirect(_options.RedirectUri, $"code=c&state={Query(uri)["state"]}");
        Assert.Equal("again", (await _gateway.SignInAsync(AppId, CancellationToken.None)).AccessToken);
    }

    // ---- accounts -------------------------------------------------------------------------------

    [Fact]
    public async Task Accounts_are_listed_with_the_token_and_the_app_id()
    {
        _http.On(HttpMethod.Get, "/trading/v1/options/accounts", HttpStatusCode.OK, """
            {"data":[{"account_id":"DOT90001","account_type":"demo","currency":"USD","balance":10000},
                     {"account_id":"ROT10002","account_type":"real","currency":"USD","balance":"25.50"}]}
            """);

        var accounts = await _gateway.GetAccountsAsync(LoginOf(LoginMethod.PersonalToken), CancellationToken.None);

        Assert.Equal([Demo, new Account("ROT10002", AccountKind.Real, "USD", 25.50m)], accounts);
        var request = Assert.Single(_http.Requests);
        Assert.Equal($"Bearer {Token}", request.Authorization);
        Assert.Equal(AppId, request.AppId);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task A_refused_token_means_the_Login_has_expired(HttpStatusCode status)
    {
        _http.On(HttpMethod.Get, "/trading/v1/options/accounts", status, """{"errors":[{"code":"Unauthorized","message":"Token expired"}]}""");

        var ex = await Assert.ThrowsAsync<LoginExpiredException>(() => _gateway.GetAccountsAsync(LoginOf(), CancellationToken.None));

        Assert.Contains("Token expired", ex.Message);
        Assert.DoesNotContain(Token, ex.Message);
    }

    // ---- trade connection --------------------------------------------------------------------

    /// <summary>From now on, a one-time password request answers <paramref name="url"/>.</summary>
    private void OtpAnswers(string url) =>
        _http.On(HttpMethod.Post, $"/accounts/{Demo.Id}/otp", HttpStatusCode.OK, $$$"""{"data":{"url":"{{{url}}}"}}""");

    [Fact]
    public async Task Connecting_uses_a_fresh_one_time_password_and_subscribes_to_the_balance()
    {
        OtpAnswers("wss://api.derivws.com/trading/v1/options/ws/demo?otp=one");

        await using var connection = await _gateway.ConnectAsync(LoginOf(), Demo, CancellationToken.None);
        var balances = new ConcurrentQueue<decimal>();
        connection.BalanceChanged += (_, b) => balances.Enqueue(b);

        var server = _transports.Latest;
        Assert.Equal("otp=one", server.ConnectedTo!.Query.TrimStart('?'));
        Assert.True(server.HasSent("\"balance\":1"));
        Assert.True(server.HasSent("\"subscribe\":1"));

        server.ServerSends("""{"msg_type":"balance","balance":{"balance":9990.5,"currency":"USD"},"req_id":1}""");
        await Eventually.True(() => balances.Contains(9990.5m), "the balance arrives");
    }

    [Fact]
    public async Task After_a_drop_it_reconnects_with_a_new_one_time_password()
    {
        OtpAnswers("wss://x/ws/demo?otp=one");
        await using var connection = await _gateway.ConnectAsync(LoginOf(), Demo, CancellationToken.None);
        OtpAnswers("wss://x/ws/demo?otp=two");

        _transports.Latest.ServerCloses();
        await Eventually.True(() => TryAdvance(TimeSpan.FromSeconds(1)) && _transports.Created.Count == 2,
            "it reconnects");

        Assert.Equal("otp=two", _transports.Latest.ConnectedTo!.Query.TrimStart('?'));
    }

    [Fact]
    public async Task A_refused_Login_while_reconnecting_stops_the_connection()
    {
        OtpAnswers("wss://x/ws/demo?otp=one");
        await using var connection = await _gateway.ConnectAsync(LoginOf(), Demo, CancellationToken.None);
        LoginExpiredException? expired = null;
        connection.LoginExpired += (_, e) => expired = e;
        _http.On(HttpMethod.Post, $"/accounts/{Demo.Id}/otp", HttpStatusCode.Unauthorized, """{"message":"Token expired"}""");

        _transports.Latest.ServerCloses();
        await Eventually.True(() => TryAdvance(TimeSpan.FromSeconds(1)) && expired is not null, "the Login is reported expired");

        await Eventually.Settle();
        Assert.Single(_transports.Created);   // gave up instead of retrying
    }

    [Fact]
    public async Task A_refused_Login_when_connecting_reaches_the_caller()
    {
        _http.On(HttpMethod.Post, $"/accounts/{Demo.Id}/otp", HttpStatusCode.Unauthorized, "{}");

        await Assert.ThrowsAsync<LoginExpiredException>(() => _gateway.ConnectAsync(LoginOf(), Demo, CancellationToken.None));
        Assert.Empty(_transports.Created);
    }

    [Fact]
    public void A_Login_never_shows_its_token()
    {
        Assert.DoesNotContain(Token, LoginOf().ToString());
    }

    // ---- helpers ----------------------------------------------------------------------------

    private bool TryAdvance(TimeSpan by)
    {
        _time.Advance(by);
        return true;
    }

    private static Dictionary<string, string> Query(Uri uri) => LoopbackQuery(uri.Query.TrimStart('?'));

    private static Dictionary<string, string> LoopbackQuery(string query) =>
        query.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1].Replace('+', ' ')));

    /// <summary>Plays the user's browser: records opened pages and can follow Deriv's redirect back to the app.</summary>
    private sealed class FakeBrowser : IExternalBrowser
    {
        public ConcurrentQueue<Uri> Opened { get; } = new();

        public Action<Uri>? OnOpen { get; set; }

        public void Open(Uri uri)
        {
            Opened.Enqueue(uri);
            OnOpen?.Invoke(uri);
        }

        /// <summary>The browser arriving at the redirect URI, as Deriv sends it after sign-in.</summary>
        public void Redirect(Uri redirectUri, string query) => _ = Task.Run(async () =>
        {
            using var client = new HttpClient();
            await client.GetAsync(new Uri($"{redirectUri.AbsoluteUri}?{query}"));
        });
    }
}
