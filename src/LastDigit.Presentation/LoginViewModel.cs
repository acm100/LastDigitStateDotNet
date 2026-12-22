using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LastDigit.Core;
using Microsoft.Extensions.Logging;

namespace LastDigit.Presentation;

/// <summary>Where the login window is.</summary>
public enum LoginStage
{
    /// <summary>No Login yet: sign in through the browser, or paste a Personal Access Token.</summary>
    SignIn,
    /// <summary>Deriv's sign-in page is open in the browser.</summary>
    WaitingForBrowser,
    LoadingAccounts,
    /// <summary>Logged in: pick the Active Account.</summary>
    ChooseAccount,
    /// <summary>Connecting Trade Mode to the chosen Account.</summary>
    Connecting,
}

/// <summary>One Account in the login window's list.</summary>
public sealed partial class AccountChoice(Account account) : ObservableObject
{
    public Account Account { get; } = account;

    /// <summary>"Demo · DOT90001" or "Real · ROT10002".</summary>
    public string Title { get; } = $"{(account.IsReal ? "Real" : "Demo")} · {account.Id}";

    public string BalanceText { get; } = account.Balance is { } b
        ? $"{b.ToString("N2", CultureInfo.InvariantCulture)} {account.Currency}".TrimEnd()
        : account.Currency;

    public bool IsReal => Account.IsReal;

    [ObservableProperty]
    public partial bool IsSelected { get; internal set; }
}

/// <summary>
/// The login window, shown when Trade Mode is switched on. Gets a Login (browser sign-in, or a pasted Personal Access
/// Token), lists the Accounts, and switches Trade Mode on for the chosen one; a Real Account needs the real-money box
/// ticked, every time. Closing or cancelling leaves Trade Mode off. One instance per open window; <see cref="Dispose"/>
/// it when the window closes, which cancels a sign-in still waiting for the browser.
/// </summary>
public sealed partial class LoginViewModel : ObservableObject, IDisposable
{
    private readonly TradeModeViewModel _trade;
    private readonly ITradingGateway _gateway;
    private readonly AppIdSetting _appId;
    private readonly ILogger<LoginViewModel> _logger;
    private CancellationTokenSource _work = new();
    private Login? _login;
    private bool _disposed;

    public LoginViewModel(TradeModeViewModel trade, ITradingGateway gateway, AppIdSetting appId, ILogger<LoginViewModel> logger)
    {
        _trade = trade;
        _gateway = gateway;
        _appId = appId;
        _logger = logger;
        AppId = appId.Value ?? "";
    }

    /// <summary>What the user's Deriv app registration needs, shown next to the App ID box.</summary>
    public string RegistrationHint =>
        $"Register an app with Deriv (developers.deriv.com) with the trade scope and the redirect URL {_gateway.SignInRedirect}.";

    public bool IsAppIdEditable => !_appId.FromEnvironment;

    [ObservableProperty]
    public partial string AppId { get; set; }

    /// <summary>A pasted Personal Access Token; cleared as soon as it is used, never stored.</summary>
    [ObservableProperty]
    public partial string PersonalToken { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSignIn), nameof(ShowWaiting), nameof(ShowAccounts), nameof(IsBusy), nameof(CanStart))]
    public partial LoginStage Stage { get; private set; } = LoginStage.SignIn;

    /// <summary>Progress, or why something failed (then <see cref="IsError"/>).</summary>
    [ObservableProperty]
    public partial string Message { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsError { get; private set; }

    public ObservableCollection<AccountChoice> Accounts { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsRealConfirmation), nameof(CanStart))]
    public partial AccountChoice? SelectedAccount { get; private set; }

    /// <summary>"I understand this account trades real money", asked every time a Real Account is chosen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStart))]
    public partial bool RealMoneyConfirmed { get; set; }

    public bool ShowSignIn => Stage == LoginStage.SignIn;

    public bool ShowWaiting => Stage == LoginStage.WaitingForBrowser;

    public bool ShowAccounts => Stage is LoginStage.ChooseAccount or LoginStage.Connecting;

    public bool IsBusy => Stage is LoginStage.WaitingForBrowser or LoginStage.LoadingAccounts or LoginStage.Connecting;

    public bool NeedsRealConfirmation => SelectedAccount?.IsReal == true;

    public bool CanStart => Stage == LoginStage.ChooseAccount && SelectedAccount is { } a && (!a.IsReal || RealMoneyConfirmed);

    /// <summary>Raised when the window should close: Trade Mode is on, or the user cancelled.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>Call once the window is open: reuses this app run's Login if there is one.</summary>
    public async Task StartAsync()
    {
        if (_trade.TakeStopReason() is { } reason)
            ShowError(reason);
        if (_trade.CurrentLogin is { } login)
            await LoadAccountsAsync(login);
    }

    [RelayCommand]
    private async Task SignIn()
    {
        if (!TryTakeAppId(out var appId))
            return;
        Stage = LoginStage.WaitingForBrowser;
        ShowInfo("Waiting for Deriv sign-in in your browser…");
        Login login;
        try
        {
            login = await _gateway.SignInAsync(appId, _work.Token);
        }
        catch (OperationCanceledException) when (_work.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            Log.SignInFailed(_logger, ex.Message);
            Stage = LoginStage.SignIn;
            ShowError($"Sign-in failed: {ex.Message}");
            return;
        }
        await LoadAccountsAsync(login);
    }

    [RelayCommand]
    private async Task UsePersonalToken()
    {
        if (!TryTakeAppId(out var appId))
            return;
        if (string.IsNullOrWhiteSpace(PersonalToken))
        {
            ShowError("Paste a Personal Access Token first.");
            return;
        }
        var login = _gateway.UsePersonalToken(appId, PersonalToken);
        PersonalToken = "";
        await LoadAccountsAsync(login);
    }

    [RelayCommand]
    private void SelectAccount(AccountChoice choice)
    {
        if (Stage != LoginStage.ChooseAccount)
            return;
        foreach (var item in Accounts)
            item.IsSelected = ReferenceEquals(item, choice);
        SelectedAccount = choice;
        RealMoneyConfirmed = false;   // asked again for every Real choice
    }

    [RelayCommand]
    private async Task StartTradeMode()
    {
        if (!CanStart || _login is not { } login || SelectedAccount is not { } choice)
            return;
        Stage = LoginStage.Connecting;
        ShowInfo($"Connecting to {choice.Title}…");
        try
        {
            await _trade.StartAsync(login, choice.Account, _work.Token);
        }
        catch (OperationCanceledException) when (_work.IsCancellationRequested)
        {
            return;
        }
        catch (LoginExpiredException ex)
        {
            BackToSignIn(ex.Message);
            return;
        }
        catch (Exception ex)
        {
            Log.ConnectFailed(_logger, ex.Message);
            Stage = LoginStage.ChooseAccount;
            ShowError($"Could not connect: {ex.Message}");
            return;
        }
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Drops this app run's Login, e.g. to sign in as someone else.</summary>
    [RelayCommand]
    private void UseAnotherLogin()
    {
        _trade.ForgetLogin();
        BackToSignIn(null);
    }

    [RelayCommand]
    private void Cancel()
    {
        _work.Cancel();
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _work.Cancel();
        _work.Dispose();
        PersonalToken = "";
    }

    // ---- helpers ----------------------------------------------------------------------------

    private async Task LoadAccountsAsync(Login login)
    {
        Stage = LoginStage.LoadingAccounts;
        ShowInfo("Loading your accounts…");
        IReadOnlyList<Account> accounts;
        try
        {
            accounts = await _gateway.GetAccountsAsync(login, _work.Token);
        }
        catch (OperationCanceledException) when (_work.IsCancellationRequested)
        {
            return;
        }
        catch (LoginExpiredException ex)
        {
            BackToSignIn(ex.Message);
            return;
        }
        catch (Exception ex)
        {
            Log.AccountsFailed(_logger, ex.Message);
            BackToSignIn($"Could not load your accounts: {ex.Message}");
            return;
        }

        _login = login;
        _trade.RememberLogin(login);
        Accounts.Clear();
        foreach (var account in accounts.OrderBy(a => a.IsReal))   // Demo first
            Accounts.Add(new AccountChoice(account));
        Stage = LoginStage.ChooseAccount;
        if (Accounts.Count == 0)
        {
            ShowError("This Deriv login has no options trading accounts.");
            return;
        }
        SelectAccount(Accounts.FirstOrDefault(a => !a.IsReal) ?? Accounts[0]);
        ShowInfo("Choose the account for Trade Mode.");
    }

    private void BackToSignIn(string? error)
    {
        _login = null;
        _trade.ForgetLogin();
        Accounts.Clear();
        SelectedAccount = null;
        Stage = LoginStage.SignIn;
        if (error is null)
            ShowInfo("");
        else
            ShowError(error);
    }

    private bool TryTakeAppId(out string appId)
    {
        appId = AppId.Trim();
        if (appId.Length == 0)
        {
            ShowError("Enter your Deriv App ID first. " + RegistrationHint);
            return false;
        }
        _appId.Save(appId);
        return true;
    }

    private void ShowInfo(string message)
    {
        Message = message;
        IsError = false;
    }

    private void ShowError(string message)
    {
        Message = message;
        IsError = true;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Deriv sign-in failed: {Message}")]
        public static partial void SignInFailed(ILogger logger, string message);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Loading the Deriv accounts failed: {Message}")]
        public static partial void AccountsFailed(ILogger logger, string message);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Connecting Trade Mode failed: {Message}")]
        public static partial void ConnectFailed(ILogger logger, string message);
    }
}
