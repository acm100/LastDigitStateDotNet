using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LastDigit.Core;
using Microsoft.Extensions.Logging;

namespace LastDigit.Presentation;

/// <summary>
/// The user's Deriv App ID (docs/adr/0004): the <see cref="EnvironmentVariable"/> wins; otherwise the value typed into the
/// login window, kept in the app's local preferences, never in the repository.
/// </summary>
public sealed class AppIdSetting(ISettingsStore settings, string? environmentValue)
{
    public const string EnvironmentVariable = "LASTDIGIT_DERIV_APP_ID";

    private readonly string? _environment = string.IsNullOrWhiteSpace(environmentValue) ? null : environmentValue.Trim();

    /// <summary>True when the environment variable sets it, so the login window can't change it.</summary>
    public bool FromEnvironment => _environment is not null;

    public string? Value => _environment ?? settings.GetString(SettingKeys.DerivAppId);

    public void Save(string appId)
    {
        if (!FromEnvironment && !string.IsNullOrWhiteSpace(appId))
            settings.SetString(SettingKeys.DerivAppId, appId.Trim());
    }
}

/// <summary>
/// Trade Mode: off at every start; switching it on shows the login window, and it is on only while a connection to the
/// Active Account is up. Holds the Login in memory for the rest of the app run (never stored), so switching Trade Mode
/// off and on again only asks for the Account. If Deriv refuses the Login, Trade Mode goes off, the Login is forgotten and
/// the login window opens again. Observation never depends on any of this (docs/adr/0003).
/// </summary>
public sealed partial class TradeModeViewModel : ObservableObject, IAsyncDisposable
{
    private readonly ITradingGateway _gateway;
    private readonly IUiDispatcher _ui;
    private readonly TimeProvider _time;
    private readonly IAppWindows _windows;
    private readonly ILogger<TradeModeViewModel> _logger;

    // UI-thread state.
    private Login? _login;
    private ITradeConnection? _connection;
    private decimal? _balance;
    private string? _stopReason;

    public TradeModeViewModel(
        ITradingGateway gateway,
        IUiDispatcher ui,
        TimeProvider time,
        IAppWindows windows,
        ILogger<TradeModeViewModel> logger)
    {
        _gateway = gateway;
        _ui = ui;
        _time = time;
        _windows = windows;
        _logger = logger;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOnDemo))]
    public partial bool IsOn { get; private set; }

    /// <summary>The Active Account, while Trade Mode is on.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOnDemo))]
    public partial Account? ActiveAccount { get; private set; }

    /// <summary>Trade Mode is on a Demo Account, where nothing done costs real money.</summary>
    public bool IsOnDemo => IsOn && ActiveAccount?.Kind == AccountKind.Demo;

    /// <summary>"DEMO 10,000.00 USD" while on; empty when off.</summary>
    [ObservableProperty]
    public partial string Badge { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsReal { get; private set; }

    /// <summary>The Login of this app run, unless Deriv said it has expired.</summary>
    public Login? CurrentLogin => _login is { } login && !login.IsExpiredAt(_time.GetUtcNow()) ? login : null;

    /// <summary>The bar's Trade Mode button: switches off, or shows the login window to switch on.</summary>
    [RelayCommand]
    private void Toggle()
    {
        if (IsOn)
            Stop();
        else
            _windows.ShowLogin();
    }

    public void RememberLogin(Login login) => _login = login;

    public void ForgetLogin() => _login = null;

    /// <summary>Why Trade Mode last went off on its own, once; null if it didn't.</summary>
    public string? TakeStopReason()
    {
        var reason = _stopReason;
        _stopReason = null;
        return reason;
    }

    /// <summary>Connects to <paramref name="account"/> and switches Trade Mode on. Call on the UI thread.</summary>
    /// <exception cref="LoginExpiredException">Deriv refused the Login, which is then forgotten.</exception>
    public async Task StartAsync(Login login, Account account, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(login);
        ArgumentNullException.ThrowIfNull(account);
        Stop();
        ITradeConnection connection;
        try
        {
            connection = await _gateway.ConnectAsync(login, account, cancellationToken);
        }
        catch (LoginExpiredException)
        {
            ForgetLogin();
            throw;
        }

        _login = login;
        _connection = connection;
        connection.BalanceChanged += OnBalanceChanged;
        connection.LoginExpired += OnLoginExpired;
        _balance = account.Balance;
        ActiveAccount = account;
        IsReal = account.IsReal;
        IsOn = true;
        UpdateBadge();
        Log.Started(_logger, account.Id, account.Kind);
    }

    /// <summary>
    /// Whether a Contract bought here has not settled yet. Kept here, not in a Strategy window, so a reopened window or a
    /// new Strategy Run can't buy a second Contract alongside it.
    /// </summary>
    [ObservableProperty]
    public partial bool HasOpenContract { get; private set; }

    /// <summary>Buys a Contract on the Active Account and waits until it settles (see <see cref="ITradeConnection.BuyAsync"/>).</summary>
    /// <exception cref="InvalidOperationException">Trade Mode is off, or a Contract is already open.</exception>
    public async Task<ContractOutcome> BuyAsync(ContractOrder order, CancellationToken cancellationToken)
    {
        if (_connection is not { } connection)
            throw new InvalidOperationException("Trade Mode is off.");
        if (HasOpenContract)
            throw new InvalidOperationException("A Contract is already open.");
        HasOpenContract = true;
        try
        {
            return await connection.BuyAsync(order, cancellationToken);
        }
        finally
        {
            HasOpenContract = false;
        }
    }

    /// <summary>Deriv's price for a Contract, without buying it (see <see cref="ITradeConnection.QuoteAsync"/>).</summary>
    /// <exception cref="InvalidOperationException">Trade Mode is off.</exception>
    public Task<PriceQuote> QuoteAsync(ContractOrder order, CancellationToken cancellationToken) =>
        _connection is { } connection
            ? connection.QuoteAsync(order, cancellationToken)
            : throw new InvalidOperationException("Trade Mode is off.");

    /// <summary>Switches Trade Mode off and closes the connection; the Login stays for this app run.</summary>
    public void Stop()
    {
        if (_connection is not { } connection)
            return;
        _connection = null;
        connection.BalanceChanged -= OnBalanceChanged;
        connection.LoginExpired -= OnLoginExpired;
        IsOn = false;
        ActiveAccount = null;
        IsReal = false;
        UpdateBadge();
        Log.Stopped(_logger);
        _ = CloseAsync(connection);
    }

    public async ValueTask DisposeAsync()
    {
        var connection = _connection;
        Stop();
        if (connection is not null)
            await connection.DisposeAsync();
    }

    // ---- connection events (any thread) → UI thread ------------------------------------------

    private void OnBalanceChanged(object? sender, decimal balance) => _ui.Post(() =>
    {
        if (!ReferenceEquals(sender, _connection))
            return;
        _balance = balance;
        UpdateBadge();
    });

    private void OnLoginExpired(object? sender, LoginExpiredException error) => _ui.Post(() =>
    {
        if (!ReferenceEquals(sender, _connection))
            return;
        Log.LoginExpired(_logger, error.Message);
        Stop();
        ForgetLogin();
        _stopReason = $"Trade Mode was switched off: {error.Message}";
        _windows.ShowLogin();
    });

    // ---- helpers ----------------------------------------------------------------------------

    private void UpdateBadge()
    {
        if (ActiveAccount is not { } account)
        {
            Badge = "";
            return;
        }
        var balance = _balance is { } b ? b.ToString("N2", CultureInfo.InvariantCulture) : "—";
        Badge = $"{(account.IsReal ? "REAL" : "DEMO")} {balance} {account.Currency}".TrimEnd();
    }

    private async Task CloseAsync(ITradeConnection connection)
    {
        try
        {
            await connection.DisposeAsync();
        }
        catch (Exception ex)
        {
            Log.CloseFailed(_logger, ex);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Trade Mode on: account {Account} ({Kind})")]
        public static partial void Started(ILogger logger, string account, AccountKind kind);

        [LoggerMessage(Level = LogLevel.Information, Message = "Trade Mode off")]
        public static partial void Stopped(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Trade Mode switched off: {Message}")]
        public static partial void LoginExpired(ILogger logger, string message);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Closing the trade connection failed")]
        public static partial void CloseFailed(ILogger logger, Exception exception);
    }
}
