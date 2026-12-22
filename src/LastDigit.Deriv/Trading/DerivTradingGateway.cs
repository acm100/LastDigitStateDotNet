using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using LastDigit.Core;
using LastDigit.Deriv.Transport;
using Microsoft.Extensions.Logging;

namespace LastDigit.Deriv.Trading;

/// <summary>Opens a web page in the user's browser. Abstracted so the sign-in can be tested without one.</summary>
public interface IExternalBrowser
{
    void Open(Uri uri);
}

/// <summary>The desktop's default browser (.NET's shell execute: the default handler on Windows, xdg-open on Linux).</summary>
public sealed class SystemBrowser : IExternalBrowser
{
    public void Open(Uri uri)
    {
        using var _ = Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    }
}

/// <summary>
/// <see cref="ITradingGateway"/> over Deriv's OAuth 2.0 (with PKCE) and REST API, and the authenticated options WebSocket
/// (docs/adr/0003, 0004). Tokens and one-time passwords are sent to Deriv only: never logged, never stored.
/// </summary>
public sealed partial class DerivTradingGateway : ITradingGateway
{
    private readonly DerivOptions _options;
    private readonly HttpClient _http;
    private readonly IExternalBrowser _browser;
    private readonly IDerivTransportFactory _transports;
    private readonly TimeProvider _time;
    private readonly ILoggerFactory _loggers;
    private readonly ILogger<DerivTradingGateway> _logger;

    public DerivTradingGateway(
        DerivOptions options,
        HttpClient http,
        IExternalBrowser browser,
        IDerivTransportFactory transports,
        TimeProvider time,
        ILoggerFactory loggers)
    {
        _options = options;
        _http = http;
        _browser = browser;
        _transports = transports;
        _time = time;
        _loggers = loggers;
        _logger = loggers.CreateLogger<DerivTradingGateway>();
    }

    public Uri SignInRedirect => _options.RedirectUri;

    public async Task<Login> SignInAsync(string appId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        appId = appId.Trim();
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = Base64Url(RandomNumberGenerator.GetBytes(16));

        await using var listener = LoopbackRedirectListener.Start(_options.RedirectUri);
        _browser.Open(AuthorizeUri(appId, challenge, state));
        Log.SignInStarted(_logger);

        IReadOnlyDictionary<string, string> answer;
        using (var timeout = new CancellationTokenSource(_options.SignInTimeout, _time))
        using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token))
        {
            try
            {
                answer = await listener.WaitAsync(linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException(
                    $"The Deriv sign-in was not finished within {_options.SignInTimeout.TotalMinutes:0} minutes.");
            }
        }

        if (answer.TryGetValue("error", out var error))
        {
            var description = answer.GetValueOrDefault("error_description");
            throw new DerivApiException("sign-in", error, string.IsNullOrEmpty(description) ? "Deriv did not sign you in." : description);
        }
        if (!answer.TryGetValue("state", out var returned) || returned != state)
            throw new DerivApiException("sign-in", "state_mismatch", "The browser's answer does not belong to this sign-in.");
        if (!answer.TryGetValue("code", out var code) || string.IsNullOrEmpty(code))
            throw new DerivApiException("sign-in", "no_code", "Deriv's answer has no authorization code.");

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = appId,
            ["code"] = code,
            ["code_verifier"] = verifier,
            ["redirect_uri"] = _options.RedirectUri.AbsoluteUri,
        });
        using var response = await _http.PostAsync(_options.TokenEndpoint, form, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new DerivApiException("token", ((int)response.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture),
                DerivRestParser.ParseErrorMessage(body) ?? response.ReasonPhrase ?? "Token exchange failed.");

        var (token, expiresIn) = DerivRestParser.ParseToken(body);
        Log.SignedIn(_logger, expiresIn?.TotalDays);
        return new Login(appId, token, LoginMethod.Browser, expiresIn is { } e ? _time.GetUtcNow() + e : null);
    }

    public Login UsePersonalToken(string appId, string token) => new(appId, token, LoginMethod.PersonalToken, null);

    public async Task<IReadOnlyList<Account>> GetAccountsAsync(Login login, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(login);
        var body = await SendAsync(login, HttpMethod.Get, "trading/v1/options/accounts", "accounts", cancellationToken).ConfigureAwait(false);
        var accounts = DerivRestParser.ParseAccounts(body, out var fields);
        Log.AccountsLoaded(_logger, accounts.Count, string.Join(", ", fields));
        return accounts;
    }

    public async Task<ITradeConnection> ConnectAsync(Login login, Account account, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(login);
        ArgumentNullException.ThrowIfNull(account);
        var connection = new DerivTradeConnection(account, ct => GetOtpUrlAsync(login, account, ct), _transports, _options, _time,
            _loggers.CreateLogger<DerivTradeConnection>());
        try
        {
            await connection.StartAsync(cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>A fresh single-use WebSocket URL for the account (valid 120 s); needed before every (re)connect.</summary>
    internal async Task<Uri> GetOtpUrlAsync(Login login, Account account, CancellationToken cancellationToken)
    {
        var body = await SendAsync(login, HttpMethod.Post, $"trading/v1/options/accounts/{Uri.EscapeDataString(account.Id)}/otp", "otp",
            cancellationToken).ConfigureAwait(false);
        return DerivRestParser.ParseOtpUrl(body);
    }

    // ---- helpers ----------------------------------------------------------------------------

    private async Task<string> SendAsync(Login login, HttpMethod method, string path, string what, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(_options.RequestTimeout, _time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        using var request = new HttpRequestMessage(method, new Uri(_options.ApiBase, path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        // Required with a Personal Access Token; the OpenAPI spec lists it as required for OAuth tokens too.
        request.Headers.Add("Deriv-App-ID", login.AppId);
        if (method == HttpMethod.Post)
            request.Content = new StringContent("{}", Encoding.UTF8, "application/json");

        using var response = await _http.SendAsync(request, linked.Token).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(linked.Token).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            var message = DerivRestParser.ParseErrorMessage(body) ?? response.ReasonPhrase ?? "";
            Log.LoginRefused(_logger, what, (int)response.StatusCode, message);
            throw new LoginExpiredException(response.StatusCode == HttpStatusCode.Forbidden
                ? $"Deriv refused the Login ({message}). Check that the app registration has the trade scope."
                : $"Deriv refused the Login ({message}). Please log in again.");
        }
        if (!response.IsSuccessStatusCode)
            throw new DerivApiException(what, ((int)response.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture),
                DerivRestParser.ParseErrorMessage(body) ?? response.ReasonPhrase ?? "Request failed.");
        return body;
    }

    private Uri AuthorizeUri(string appId, string challenge, string state)
    {
        var query = string.Join("&", new Dictionary<string, string>
        {
            ["response_type"] = "code",
            ["client_id"] = appId,
            ["redirect_uri"] = _options.RedirectUri.AbsoluteUri,
            ["scope"] = _options.Scope,
            ["state"] = state,
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256",
        }.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"));
        return new UriBuilder(_options.AuthorizeEndpoint) { Query = query }.Uri;
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Deriv sign-in opened in the browser")]
        public static partial void SignInStarted(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "Signed in to Deriv; the Login expires in {Days} days")]
        public static partial void SignedIn(ILogger logger, double? days);

        [LoggerMessage(Level = LogLevel.Information, Message = "Loaded {Count} Deriv accounts (fields: {Fields})")]
        public static partial void AccountsLoaded(ILogger logger, int count, string fields);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Deriv refused the Login on {Request}: HTTP {Status} {Message}")]
        public static partial void LoginRefused(ILogger logger, string request, int status, string message);
    }
}
