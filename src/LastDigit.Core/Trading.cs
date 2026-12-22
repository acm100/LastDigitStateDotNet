namespace LastDigit.Core;

/// <summary>Whether an <see cref="Account"/> trades virtual money (Demo) or real money (Real).</summary>
public enum AccountKind
{
    Demo,
    Real,
}

/// <summary>One of the logged-in user's Deriv options trading accounts.</summary>
/// <param name="Id">Deriv's account id.</param>
/// <param name="Balance">Balance when the list was fetched, if Deriv sent one.</param>
public sealed record Account(string Id, AccountKind Kind, string Currency, decimal? Balance)
{
    public bool IsReal => Kind == AccountKind.Real;
}

/// <summary>How a <see cref="Login"/> was obtained.</summary>
public enum LoginMethod
{
    /// <summary>Deriv's sign-in page in the system browser (OAuth 2.0 with PKCE).</summary>
    Browser,
    /// <summary>A Personal Access Token pasted by the user.</summary>
    PersonalToken,
}

/// <summary>
/// The user's permission for the app to act on their Accounts. Held in memory only, never stored. Its
/// <see cref="ToString"/> never shows the token, so a Login can't leak into the log by accident.
/// </summary>
public sealed class Login
{
    public Login(string appId, string accessToken, LoginMethod method, DateTimeOffset? expiresAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        AppId = appId.Trim();
        AccessToken = accessToken.Trim();
        Method = method;
        ExpiresAt = expiresAt;
    }

    /// <summary>The id of the user's Deriv app registration this Login was made for.</summary>
    public string AppId { get; }

    /// <summary>The bearer token. Pass it to Deriv only; never log or store it.</summary>
    public string AccessToken { get; }

    public LoginMethod Method { get; }

    /// <summary>When Deriv said the token expires; null if unknown (a pasted token).</summary>
    public DateTimeOffset? ExpiresAt { get; }

    public bool IsExpiredAt(DateTimeOffset now) => ExpiresAt is { } at && now >= at;

    public override string ToString() => $"Login({Method}, app {AppId}, token hidden)";
}

/// <summary>Deriv refused the <see cref="Login"/>: it expired, was revoked, or lacks the trade scope.</summary>
public sealed class LoginExpiredException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The connection Trade Mode keeps to the Active Account. It reconnects on its own until disposed.</summary>
/// <remarks>Events may be raised on any thread; consumers marshal to their own thread.</remarks>
public interface ITradeConnection : IAsyncDisposable
{
    /// <summary>The Active Account.</summary>
    Account Account { get; }

    /// <summary>The newest balance Deriv sent, in <see cref="Account"/>'s currency.</summary>
    event EventHandler<decimal>? BalanceChanged;

    /// <summary>Deriv refused the Login while reconnecting; the connection has stopped for good.</summary>
    event EventHandler<LoginExpiredException>? LoginExpired;
}

/// <summary>Logging in to Deriv and reaching the user's Accounts. Implemented by an adapter (Deriv).</summary>
public interface ITradingGateway
{
    /// <summary>Where Deriv sends the browser back after sign-in; the user's app registration must list it exactly.</summary>
    Uri SignInRedirect { get; }

    /// <summary>Signs in through Deriv's page in the system browser and waits for the answer.</summary>
    /// <exception cref="OperationCanceledException">Cancelled, or the sign-in was not finished in time.</exception>
    Task<Login> SignInAsync(string appId, CancellationToken cancellationToken);

    /// <summary>A Login from a pasted Personal Access Token; Deriv checks it on first use.</summary>
    Login UsePersonalToken(string appId, string token);

    /// <summary>Every options trading Account of the user, Demo and Real.</summary>
    /// <exception cref="LoginExpiredException">Deriv refused the Login.</exception>
    Task<IReadOnlyList<Account>> GetAccountsAsync(Login login, CancellationToken cancellationToken);

    /// <summary>Connects to <paramref name="account"/>; returns once the first connection is up.</summary>
    /// <exception cref="LoginExpiredException">Deriv refused the Login.</exception>
    Task<ITradeConnection> ConnectAsync(Login login, Account account, CancellationToken cancellationToken);
}
