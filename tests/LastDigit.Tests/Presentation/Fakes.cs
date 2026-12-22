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
