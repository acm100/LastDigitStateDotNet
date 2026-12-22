using LastDigit.Core;
using LastDigit.Presentation;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LastDigit.Tests.Presentation;

/// <summary>Trade Mode and the login window, against a gateway the test drives.</summary>
public sealed class TradeModeTests : IAsyncDisposable
{
    private static readonly Account Demo = new("DOT1", AccountKind.Demo, "USD", 10000m);
    private static readonly Account Real = new("ROT2", AccountKind.Real, "USD", 25.5m);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeGateway _gateway = new();
    private readonly FakeAppWindows _windows = new();
    private readonly MemorySettings _settings = new();
    private readonly TradeModeViewModel _trade;

    public TradeModeTests()
    {
        _trade = new TradeModeViewModel(_gateway, new ImmediateDispatcher(), _time, _windows, NullLogger<TradeModeViewModel>.Instance);
    }

    public ValueTask DisposeAsync() => _trade.DisposeAsync();

    private LoginViewModel Window(string? environmentAppId = null) =>
        new(_trade, _gateway, new AppIdSetting(_settings, environmentAppId), NullLogger<LoginViewModel>.Instance);

    private async Task<LoginViewModel> LoggedInWindow()
    {
        var window = Window();
        window.AppId = "123";
        await window.SignInCommand.ExecuteAsync(null);
        return window;
    }

    [Fact]
    public void Trade_Mode_starts_off_and_switching_it_on_shows_the_login_window()
    {
        Assert.False(_trade.IsOn);

        _trade.ToggleCommand.Execute(null);

        Assert.Equal(1, _windows.LoginShown);
        Assert.False(_trade.IsOn);   // only a Login and an Account switch it on
    }

    [Fact]
    public async Task Without_an_App_ID_the_window_explains_the_registration_and_does_not_sign_in()
    {
        var window = Window();

        await window.SignInCommand.ExecuteAsync(null);

        Assert.True(window.IsError);
        Assert.Contains("http://localhost:53682/callback", window.Message);
        Assert.Equal(0, _gateway.SignIns);
    }

    [Fact]
    public async Task The_App_ID_is_saved_locally_but_the_environment_variable_wins()
    {
        var window = Window();
        window.AppId = " 123 ";
        await window.SignInCommand.ExecuteAsync(null);
        Assert.Equal("123", _settings.GetString(SettingKeys.DerivAppId));

        var fromEnvironment = Window(environmentAppId: "999");
        Assert.Equal("999", fromEnvironment.AppId);
        Assert.False(fromEnvironment.IsAppIdEditable);
    }

    [Fact]
    public async Task After_sign_in_the_accounts_are_listed_with_the_Demo_Account_selected()
    {
        var window = await LoggedInWindow();

        Assert.Equal(LoginStage.ChooseAccount, window.Stage);
        Assert.Equal(["Demo · DOT1", "Real · ROT2"], window.Accounts.Select(a => a.Title));
        Assert.Same(window.Accounts[0], window.SelectedAccount);
        Assert.True(window.CanStart);
    }

    [Fact]
    public async Task Starting_switches_Trade_Mode_on_and_closes_the_window()
    {
        var window = await LoggedInWindow();
        var closed = false;
        window.CloseRequested += (_, _) => closed = true;

        await window.StartTradeModeCommand.ExecuteAsync(null);

        Assert.True(closed);
        Assert.True(_trade.IsOn);
        Assert.Equal(Demo, _trade.ActiveAccount);
        Assert.Equal("DEMO 10,000.00 USD", _trade.Badge);
        Assert.False(_trade.IsReal);
    }

    [Fact]
    public async Task A_Real_Account_needs_the_real_money_box_ticked_every_time()
    {
        var window = await LoggedInWindow();

        window.SelectAccountCommand.Execute(window.Accounts[1]);
        Assert.True(window.NeedsRealConfirmation);
        Assert.False(window.CanStart);
        await window.StartTradeModeCommand.ExecuteAsync(null);
        Assert.False(_trade.IsOn);

        window.RealMoneyConfirmed = true;
        await window.StartTradeModeCommand.ExecuteAsync(null);
        Assert.True(_trade.IsOn);
        Assert.True(_trade.IsReal);
        Assert.Equal("REAL 25.50 USD", _trade.Badge);

        _trade.ToggleCommand.Execute(null);   // off
        var again = Window();
        await again.StartAsync();
        again.SelectAccountCommand.Execute(again.Accounts[1]);
        Assert.False(again.CanStart);         // the confirmation is not remembered
    }

    [Fact]
    public async Task Switching_off_and_on_again_reuses_the_Login_of_this_run()
    {
        var window = await LoggedInWindow();
        await window.StartTradeModeCommand.ExecuteAsync(null);

        _trade.ToggleCommand.Execute(null);
        Assert.False(_trade.IsOn);
        Assert.True(_gateway.Latest!.IsDisposed);

        var again = Window();
        await again.StartAsync();
        Assert.Equal(LoginStage.ChooseAccount, again.Stage);
        Assert.Equal(1, _gateway.SignIns);
    }

    [Fact]
    public async Task An_expired_Login_is_not_reused()
    {
        _gateway.ExpiresIn = TimeSpan.FromDays(30);
        await LoggedInWindow();

        _time.Advance(TimeSpan.FromDays(31));

        var again = Window();
        await again.StartAsync();
        Assert.Equal(LoginStage.SignIn, again.Stage);
    }

    [Fact]
    public async Task Cancelling_leaves_Trade_Mode_off()
    {
        var window = Window();
        window.AppId = "123";
        _gateway.SignInWaits = true;
        var signIn = window.SignInCommand.ExecuteAsync(null);
        Assert.Equal(LoginStage.WaitingForBrowser, window.Stage);

        window.CancelCommand.Execute(null);
        await signIn;

        Assert.False(_trade.IsOn);
        Assert.Null(_trade.CurrentLogin);
    }

    [Fact]
    public async Task A_refused_pasted_token_returns_to_sign_in_with_the_reason_and_is_cleared()
    {
        _gateway.AccountsFail = new LoginExpiredException("Deriv refused the Login (invalid token).");
        var window = Window();
        window.AppId = "123";
        window.PersonalToken = "pat-secret";

        await window.UsePersonalTokenCommand.ExecuteAsync(null);

        Assert.Equal(LoginStage.SignIn, window.Stage);
        Assert.True(window.IsError);
        Assert.Contains("invalid token", window.Message);
        Assert.Equal("", window.PersonalToken);
        Assert.Null(_trade.CurrentLogin);
    }

    [Fact]
    public async Task Balance_updates_reach_the_badge()
    {
        var window = await LoggedInWindow();
        await window.StartTradeModeCommand.ExecuteAsync(null);

        _gateway.Latest!.SendBalance(9_990.5m);

        Assert.Equal("DEMO 9,990.50 USD", _trade.Badge);
    }

    [Fact]
    public async Task When_Deriv_refuses_the_Login_Trade_Mode_goes_off_and_the_login_window_reopens()
    {
        var window = await LoggedInWindow();
        await window.StartTradeModeCommand.ExecuteAsync(null);

        _gateway.Latest!.Expire();

        Assert.False(_trade.IsOn);
        Assert.Null(_trade.CurrentLogin);
        Assert.Equal(1, _windows.LoginShown);
        var reopened = Window();
        await reopened.StartAsync();
        Assert.True(reopened.IsError);
        Assert.Contains("Token expired", reopened.Message);
        Assert.Equal(LoginStage.SignIn, reopened.Stage);
    }

    /// <summary>A gateway whose answers the test sets.</summary>
    private sealed class FakeGateway : ITradingGateway
    {
        public int SignIns { get; private set; }

        public bool SignInWaits { get; set; }

        public TimeSpan? ExpiresIn { get; set; }

        public Exception? AccountsFail { get; set; }

        public FakeConnection? Latest { get; private set; }

        public Uri SignInRedirect { get; } = new("http://localhost:53682/callback");

        public async Task<Login> SignInAsync(string appId, CancellationToken cancellationToken)
        {
            SignIns++;
            if (SignInWaits)
                await Task.Delay(Timeout.Infinite, cancellationToken);
            return new Login(appId, "token", LoginMethod.Browser,
                ExpiresIn is { } e ? new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero) + e : null);
        }

        public Login UsePersonalToken(string appId, string token) => new(appId, token, LoginMethod.PersonalToken, null);

        public Task<IReadOnlyList<Account>> GetAccountsAsync(Login login, CancellationToken cancellationToken) =>
            AccountsFail is { } error
                ? Task.FromException<IReadOnlyList<Account>>(error)
                : Task.FromResult<IReadOnlyList<Account>>([Real, Demo]);

        public Task<ITradeConnection> ConnectAsync(Login login, Account account, CancellationToken cancellationToken)
        {
            Latest = new FakeConnection(account);
            return Task.FromResult<ITradeConnection>(Latest);
        }
    }

    private sealed class FakeConnection(Account account) : ITradeConnection
    {
        public Task<PriceQuote> QuoteAsync(ContractOrder order, CancellationToken cancellationToken) =>
            throw new NotSupportedException("Trade Mode tests ask no prices.");

        public Task<ContractOutcome> BuyAsync(ContractOrder order, CancellationToken cancellationToken) =>
            throw new NotSupportedException("Trade Mode tests buy no Contracts.");

        public Account Account { get; } = account;

        public bool IsDisposed { get; private set; }

        public event EventHandler<decimal>? BalanceChanged;

        public event EventHandler<LoginExpiredException>? LoginExpired;

        public void SendBalance(decimal balance) => BalanceChanged?.Invoke(this, balance);

        public void Expire() => LoginExpired?.Invoke(this, new LoginExpiredException("Deriv refused the Login (Token expired)."));

        public ValueTask DisposeAsync()
        {
            IsDisposed = true;
            return ValueTask.CompletedTask;
        }
    }
}
