using LastDigit.Core;
using LastDigit.Presentation;

namespace LastDigit.Tests.Presentation;

/// <summary>A feed the test drives by hand.</summary>
internal sealed class FakeTickFeed : ITickFeed
{
    public event EventHandler<ConnectionState>? ConnectionStateChanged;
    public event EventHandler<HistoryLoaded>? HistoryLoaded;
    public event EventHandler<TickReceived>? TickReceived;

    public ConnectionState State { get; private set; } = ConnectionState.Disconnected;

    public Symbol? Started { get; private set; }

    public List<Symbol> SwitchedTo { get; } = [];

    public Func<IReadOnlyList<Symbol>> Symbols { get; set; } = () => [];

    public int SymbolRequests { get; private set; }

    public Task<IReadOnlyList<Symbol>> GetSymbolsAsync(CancellationToken cancellationToken)
    {
        SymbolRequests++;
        return Task.FromResult(Symbols());
    }

    public Task StartAsync(Symbol symbol, CancellationToken cancellationToken)
    {
        Started = symbol;
        return Task.CompletedTask;
    }

    public Task SwitchSymbolAsync(Symbol symbol, CancellationToken cancellationToken)
    {
        SwitchedTo.Add(symbol);
        return Task.CompletedTask;
    }

    public void SetState(ConnectionState state)
    {
        State = state;
        ConnectionStateChanged?.Invoke(this, state);
    }

    public void LoadHistory(Symbol symbol, DateTimeOffset receivedAt, params Tick[] ticks) =>
        HistoryLoaded?.Invoke(this, new HistoryLoaded(symbol, ticks, receivedAt));

    public void SendTick(Tick tick, DateTimeOffset receivedAt) =>
        TickReceived?.Invoke(this, new TickReceived(tick, receivedAt));

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>Runs posted work immediately: the test thread plays the UI thread.</summary>
internal sealed class ImmediateDispatcher : IUiDispatcher
{
    public void Post(Action action) => action();
}

internal sealed class MemorySettings : ISettingsStore
{
    public Dictionary<string, string> Values { get; } = [];

    public string? GetString(string key) => Values.GetValueOrDefault(key);

    public void SetString(string key, string value) => Values[key] = value;
}

internal sealed class FakeAppWindows : IAppWindows
{
    public int LogShown { get; private set; }

    public int DigitTimelinesShown { get; private set; }

    public void ShowLog() => LogShown++;

    public void ShowDigitTimelines() => DigitTimelinesShown++;

    public int FrequencyHistoryShown { get; private set; }

    public void ShowFrequencyHistory() => FrequencyHistoryShown++;

    public int JumpVolatilityShown { get; private set; }

    public void ShowJumpVolatility() => JumpVolatilityShown++;

    public int LoginShown { get; private set; }

    public void ShowLogin() => LoginShown++;

    public int StrategyShown { get; private set; }

    public void ShowStrategy() => StrategyShown++;

    public int BacktestShown { get; private set; }

    public void ShowBacktest() => BacktestShown++;
}

internal sealed class FakeClipboard : IClipboardService
{
    public string? Text { get; private set; }

    public Task SetTextAsync(string text)
    {
        Text = text;
        return Task.CompletedTask;
    }
}

internal sealed class FakeFolderOpener : IFolderOpener
{
    public List<string> Opened { get; } = [];

    public void Open(string path) => Opened.Add(path);
}

/// <summary>Holds posted work until the test runs it, to model the UI thread being busy.</summary>
internal sealed class QueueDispatcher : IUiDispatcher
{
    private readonly Queue<Action> _queue = new();

    public void Post(Action action) => _queue.Enqueue(action);

    public int Pending => _queue.Count;

    public void RunAll()
    {
        while (_queue.TryDequeue(out var action))
            action();
    }
}

/// <summary>A history source whose downloads the test completes or fails by hand.</summary>
internal sealed class FakeTickHistorySource : ITickHistorySource
{
    public List<Request> Requests { get; } = [];

    public Request Latest => Requests[^1];

    public Task<IReadOnlyList<Tick>> GetTicksAsync(Symbol symbol, DateTimeOffset from, DateTimeOffset to, IProgress<int>? progress,
        CancellationToken cancellationToken)
    {
        var request = new Request(symbol, from, to, progress, cancellationToken);
        Requests.Add(request);
        cancellationToken.Register(() => request.Result.TrySetCanceled(cancellationToken));
        return request.Result.Task;
    }

    internal sealed record Request(Symbol Symbol, DateTimeOffset From, DateTimeOffset To, IProgress<int>? Progress, CancellationToken Token)
    {
        public TaskCompletionSource<IReadOnlyList<Tick>> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}

/// <summary>A trading gateway whose connection buys Contracts the test settles by hand.</summary>
internal sealed class ScriptedGateway : ITradingGateway
{
    public ScriptedConnection? Latest { get; private set; }

    public Uri SignInRedirect { get; } = new("http://localhost:53682/callback");

    public Task<Login> SignInAsync(string appId, CancellationToken cancellationToken) =>
        Task.FromResult(new Login(appId, "token", LoginMethod.Browser, null));

    public Login UsePersonalToken(string appId, string token) => new(appId, token, LoginMethod.PersonalToken, null);

    public Task<IReadOnlyList<Account>> GetAccountsAsync(Login login, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Account>>([]);

    public Task<ITradeConnection> ConnectAsync(Login login, Account account, CancellationToken cancellationToken)
    {
        Latest = new ScriptedConnection(account);
        return Task.FromResult<ITradeConnection>(Latest);
    }
}

/// <summary>Records every <see cref="ContractOrder"/>; each stays open until the test settles it.</summary>
internal sealed class ScriptedConnection(Account account) : ITradeConnection
{
    private readonly List<(ContractOrder Order, TaskCompletionSource<ContractOutcome> Outcome)> _orders = [];

    public Account Account { get; } = account;

    public IReadOnlyList<ContractOrder> Orders => [.. _orders.Select(o => o.Order)];

    public bool IsDisposed { get; private set; }

    public event EventHandler<decimal>? BalanceChanged;

    public event EventHandler<LoginExpiredException>? LoginExpired;

    /// <summary>Every Contract a price was asked for, in order.</summary>
    public List<ContractOrder> Quoted { get; } = [];

    /// <summary>Deriv's price for each Contract: by default a stake of 1.00 paying 1.09.</summary>
    public Func<ContractOrder, PriceQuote> Prices { get; set; } = _ => new PriceQuote(1.00m, 1.09m, null);

    public Task<PriceQuote> QuoteAsync(ContractOrder order, CancellationToken cancellationToken)
    {
        Quoted.Add(order);
        return Task.FromResult(Prices(order));
    }

    public Task<ContractOutcome> BuyAsync(ContractOrder order, CancellationToken cancellationToken)
    {
        var outcome = new TaskCompletionSource<ContractOutcome>();
        _orders.Add((order, outcome));
        return outcome.Task;
    }

    /// <summary>Settles the newest Contract as won: Deriv pays the Stake plus <paramref name="profit"/>.</summary>
    public void Win(decimal profit, DateTimeOffset at) => Settle(o => new ContractOutcome(
        ContractResult.Won, o.Stake, o.Stake + profit, profit, 1000 + _orders.Count, at));

    public void Lose(DateTimeOffset at) => Settle(o => new ContractOutcome(
        ContractResult.Lost, o.Stake, 0m, -o.Stake, 1000 + _orders.Count, at));

    public void Reject(string reason, DateTimeOffset at) => Settle(o => new ContractOutcome(
        ContractResult.Rejected, o.Stake, null, 0m, null, at, reason));

    public void Unknown(string reason, DateTimeOffset at) => Settle(o => new ContractOutcome(
        ContractResult.Unknown, o.Stake, null, 0m, 1000 + _orders.Count, at, reason));

    private void Settle(Func<ContractOrder, ContractOutcome> outcome)
    {
        var (order, pending) = _orders[^1];
        pending.SetResult(outcome(order));
    }

    public void Expire() => LoginExpired?.Invoke(this, new LoginExpiredException("Deriv refused the Login (Token expired)."));

    public void SendBalance(decimal balance) => BalanceChanged?.Invoke(this, balance);

    public ValueTask DisposeAsync()
    {
        IsDisposed = true;
        return ValueTask.CompletedTask;
    }
}

/// <summary>Keeps the Contract records instead of writing a CSV file.</summary>
internal sealed class MemoryRecorder : IContractRecorder
{
    public List<ContractRecord> Records { get; } = [];

    public string Folder => "trades";

    /// <summary>Throws on every record, like a recorder hitting an unexpected error.</summary>
    public bool Fail { get; set; }

    public void Record(ContractRecord record)
    {
        if (Fail)
            throw new InvalidOperationException("Simulated recorder failure.");
        Records.Add(record);
    }
}

/// <summary>A model the test controls: it gives <see cref="Predict"/>'s probabilities and keeps the features it saw.</summary>
internal sealed class FakeDigitModel(ModelDescription description, Func<IReadOnlyList<int>, double[]> predict) : IDigitModel
{
    public ModelDescription Description { get; } = description;

    public List<IReadOnlyList<int>> Seen { get; } = [];

    public bool IsDisposed { get; private set; }

    public IReadOnlyList<double> Predict(IReadOnlyList<int> features)
    {
        Seen.Add(features);
        return predict(features);
    }

    public void Dispose() => IsDisposed = true;

    /// <summary>A model of <paramref name="kind"/> for <paramref name="symbolCode"/> at <paramref name="duration"/>.</summary>
    public static FakeDigitModel For(string symbolCode, int duration, double[] probabilities, string kind = "gru",
        bool trusted = false, bool? gatePassed = null) =>
        new(new ModelDescription(symbolCode, duration, kind, kind + " model", ModelFeatures.Version, trusted,
                new GateVerdict(gatePassed ?? trusted, Judged: true, "", []), "a test"),
            _ => probabilities);
}

/// <summary>The models folder, as the test fills it.</summary>
internal sealed class FakeModelSource : IDigitModelSource
{
    public List<FakeDigitModel> Models { get; } = [];

    public IReadOnlyList<IDigitModel> Load() => [.. Models];
}

/// <summary>A payout table the test fills, the same for every Volatility index.</summary>
internal sealed class MemoryPayoutTable : IPayoutTableSource
{
    public Dictionary<DigitContract, decimal> Payouts { get; } = [];

    public IReadOnlyDictionary<DigitContract, decimal> Load(string symbolCode) => Payouts;
}

/// <summary>Keeps every message logged, as written.</summary>
internal sealed class RecordingLogger<T> : Microsoft.Extensions.Logging.ILogger<T>
{
    public List<string> Lines { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

    public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId,
        TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Lines.Add(formatter(state, exception));
}
