using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LastDigit.Core;
using Microsoft.Extensions.Logging;

namespace LastDigit.Presentation;

/// <summary>
/// The whole bar: ten digit cells, the symbol choice, the Timeline and the status bulb.
/// Mediates between the <see cref="ITickFeed"/> (any thread) and the UI (via <see cref="IUiDispatcher"/>);
/// the <see cref="TickWindow"/> is only ever touched on the UI thread.
/// </summary>
public sealed partial class BarViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan StatusRefresh = TimeSpan.FromSeconds(1);

    private readonly ITickFeed _feed;
    private readonly IUiDispatcher _ui;
    private readonly ISettingsStore _settings;
    private readonly TimeProvider _time;
    private readonly ILogger<BarViewModel> _logger;
    private readonly IAppWindows _windows;

    // UI-thread state.
    private TickWindow? _window;
    private ConnectionState _connection;
    private DateTimeOffset? _lastReceivedAt;
    private bool _symbolsLoaded;
    private int _loadingSymbols;     // 1 while a symbol-list request runs (set from any thread)
    private bool _applyingSymbol;   // set while the code (not the user) changes SelectedSymbol
    private ITimer? _statusTimer;
    private bool _autoSelectPending = true;  // the next history (start or symbol switch) picks the lowest digit

    public BarViewModel(
        ITickFeed feed,
        IUiDispatcher ui,
        ISettingsStore settings,
        TimeProvider time,
        ILogger<BarViewModel> logger,
        IAppWindows windows)
    {
        _feed = feed;
        _ui = ui;
        _settings = settings;
        _time = time;
        _logger = logger;
        _windows = windows;
        _connection = feed.State;

        Digits = [.. Enumerable.Range(0, 10).Select(d => new DigitCellViewModel(d))];
        Digits[0].IsSelected = true;   // until the history arrives and the lowest digit is chosen

        _applyingSymbol = true;
        SelectedSymbol = RestoreSymbol();
        Symbols.Add(SelectedSymbol);
        _applyingSymbol = false;

        UpdateStatus();
    }

    /// <summary>Cells for digits 0–9, in order.</summary>
    public IReadOnlyList<DigitCellViewModel> Digits { get; }

    /// <summary>Observable symbols (Volatility indices). Holds only the saved symbol until Deriv sends the list.</summary>
    public ObservableCollection<Symbol> Symbols { get; } = [];

    public TimelineViewModel Timeline { get; } = new();

    [ObservableProperty]
    public partial Symbol SelectedSymbol { get; set; }

    [ObservableProperty]
    public partial int SelectedDigit { get; private set; }

    /// <summary>Timeline Lengths the user can choose from, in ticks.</summary>
    public IReadOnlyList<int> TimelineLengths { get; } = [50, 100, 250, 500, 750, 1000];

    /// <summary>The Timeline Length; also the number of newest ticks the Digit Frequencies count. Every start is 1000.</summary>
    [ObservableProperty]
    public partial int SelectedTimelineLength { get; set; } = TickWindow.DefaultCapacity;

    [ObservableProperty]
    public partial FeedStatus Status { get; private set; } = FeedStatus.Waiting;

    /// <summary>Plain-language explanation of <see cref="Status"/>, for the bulb's tooltip.</summary>
    [ObservableProperty]
    public partial string StatusDescription { get; private set; } = "";

    /// <summary>Subscribes to the feed, starts it with the saved symbol, and loads the symbol list.</summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _feed.ConnectionStateChanged += OnConnectionStateChanged;
        _feed.HistoryLoaded += OnHistoryLoaded;
        _feed.TickReceived += OnTickReceived;
        _statusTimer = _time.CreateTimer(_ => _ui.Post(UpdateStatus), null, StatusRefresh, StatusRefresh);

        await _feed.StartAsync(SelectedSymbol, cancellationToken).ConfigureAwait(false);
        await LoadSymbolsAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Clicking the status bulb opens the log window.</summary>
    [RelayCommand]
    private void ShowLog() => _windows.ShowLog();

    /// <summary>The button next to the Timeline Length box opens the Digit Timelines window.</summary>
    [RelayCommand]
    private void ShowDigitTimelines() => _windows.ShowDigitTimelines();

    /// <summary>The button after it opens the Frequency History window.</summary>
    [RelayCommand]
    private void ShowFrequencyHistory() => _windows.ShowFrequencyHistory();

    /// <summary>The button after it opens the Jump Volatility window.</summary>
    [RelayCommand]
    private void ShowJumpVolatility() => _windows.ShowJumpVolatility();

    /// <summary>The Strategy window.</summary>
    [RelayCommand]
    private void ShowStrategy() => _windows.ShowStrategy();

    /// <summary>The Backtest window.</summary>
    [RelayCommand]
    private void ShowBacktest() => _windows.ShowBacktest();

    [RelayCommand]
    private void SelectDigit(int digit)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(digit);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(digit, 9);
        if (digit == SelectedDigit)
            return;

        Digits[SelectedDigit].IsSelected = false;
        SelectedDigit = digit;
        Digits[digit].IsSelected = true;
        Timeline.Select(digit);
    }

    partial void OnSelectedTimelineLengthChanged(int value)
    {
        if (value < 1)
            return;
        Timeline.SetLength(value);
        UpdateDigits();   // the Selected Digit stays, even if another digit is now the lowest
    }

    partial void OnSelectedSymbolChanged(Symbol value)
    {
        if (_applyingSymbol || value is null)
            return;

        // The user picked another symbol: forget the old data at once, remember the choice, and switch the feed.
        _settings.SetString(SettingKeys.SymbolCode, value.Code);
        _autoSelectPending = true;
        ShowWindow(null);
        _lastReceivedAt = null;
        UpdateStatus();
        _ = SwitchFeedAsync(value);
    }

    // ---- feed events (any thread) → UI thread ------------------------------------------------

    private void OnConnectionStateChanged(object? sender, ConnectionState state) => _ui.Post(() =>
    {
        _connection = state;
        UpdateStatus();
    });

    private void OnHistoryLoaded(object? sender, HistoryLoaded history) => _ui.Post(() =>
    {
        if (history.Symbol.Code != SelectedSymbol.Code)
            return; // a late answer for a symbol the user already switched away from

        var window = new TickWindow(history.Symbol);
        window.Reset(history.Ticks);
        ShowWindow(window);
        if (_autoSelectPending && window.Count > 0)
        {
            // Start or symbol switch (not a reconnect): begin on the least frequent digit.
            _autoSelectPending = false;
            SelectDigit(LowestDigit());
        }
        _lastReceivedAt = history.ReceivedAt;
        UpdateStatus();

        if (!_symbolsLoaded)
            _ = LoadSymbolsAsync(CancellationToken.None); // the first attempt failed; the connection works now
    });

    private void OnTickReceived(object? sender, TickReceived received) => _ui.Post(() =>
    {
        if (_window is null)
            return;
        _lastReceivedAt = received.ReceivedAt;
        UpdateStatus();   // first: whoever reacts to the new Tick must already see the feed live again
        if (_window.Add(received.Tick) is TickAddResult.Appended or TickAddResult.Inserted)
            UpdateDigits();
    });

    // ---- helpers ----------------------------------------------------------------------------

    private void ShowWindow(TickWindow? window)
    {
        _window = window;
        Timeline.Show(window);
        UpdateDigits();
    }

    private void UpdateDigits()
    {
        var statistics = _window?.GetStatistics(SelectedTimelineLength) ?? DigitStatistics.FromCounts(new int[10]);
        foreach (var cell in Digits)
            cell.Update(statistics[cell.Digit]);

        var counts = Digits.Select(c => c.Count).ToArray();
        int min = counts.Min(), max = counts.Max();
        foreach (var cell in Digits)
        {
            cell.Rank = min == max ? DigitRank.Middle   // no data, or all equal: nothing stands out
                : cell.Count == min ? DigitRank.Lowest
                : cell.Count == max ? DigitRank.Highest
                : DigitRank.Middle;
        }
    }

    private void UpdateStatus()
    {
        var now = _time.GetUtcNow();
        Status = FeedStatusRule.Evaluate(_connection, _lastReceivedAt, now);
        StatusDescription = (Status, _connection) switch
        {
            (FeedStatus.Live, _) => $"Live · {SelectedSymbol.Code}",
            (FeedStatus.Down, _) => "Disconnected · reconnecting",
            (_, ConnectionState.Connecting) => "Connecting to Deriv",
            (_, ConnectionState.LoadingHistory) => $"Loading {SelectedSymbol.Code} history",
            (_, ConnectionState.Streaming) when _lastReceivedAt is { } at =>
                $"No tick for {(now - at).TotalSeconds:0} s",
            _ => "Waiting for data",
        };
    }

    private async Task LoadSymbolsAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _loadingSymbols, 1) == 1)
            return;
        try
        {
            var symbols = await _feed.GetSymbolsAsync(cancellationToken).ConfigureAwait(false);
            _ui.Post(() => ApplySymbols(symbols));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.SymbolsFailed(_logger, ex);
        }
        finally
        {
            Volatile.Write(ref _loadingSymbols, 0);
        }
    }

    private void ApplySymbols(IReadOnlyList<Symbol> symbols)
    {
        if (symbols.Count == 0)
            return;

        _applyingSymbol = true;
        try
        {
            var current = SelectedSymbol;
            Symbols.Clear();
            foreach (var symbol in symbols)
                Symbols.Add(symbol);
            if (!symbols.Contains(current))
                Symbols.Insert(0, current); // keep the observed symbol choosable even if Deriv stopped listing it
            // Re-select the list's own instance: it has Deriv's display name and pip size, and the picker
            // matches by reference on some platforms. Symbols compare equal by code, so the setter would
            // ignore a same-code assignment; clearing first forces the swap.
            SelectedSymbol = null!;
            SelectedSymbol = Symbols.First(s => s.Equals(current));
            _symbolsLoaded = true;
        }
        finally
        {
            _applyingSymbol = false;
        }
    }

    private async Task SwitchFeedAsync(Symbol symbol)
    {
        try
        {
            await _feed.SwitchSymbolAsync(symbol, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.SwitchFailed(_logger, symbol.Code, ex);
        }
    }

    /// <summary>The digit with the lowest Digit Frequency; the smaller digit wins a tie.</summary>
    private int LowestDigit() => Digits.MinBy(c => c.Count)!.Digit;

    /// <summary>The saved symbol; its pip size is a guess until Deriv confirms it with the history.</summary>
    private Symbol RestoreSymbol() =>
        _settings.GetString(SettingKeys.SymbolCode) is { Length: > 0 } code && code != Symbol.Default.Code
            ? new Symbol(code, code, Symbol.Default.PipSize)
            : Symbol.Default;

    public void Dispose()
    {
        _statusTimer?.Dispose();
        _feed.ConnectionStateChanged -= OnConnectionStateChanged;
        _feed.HistoryLoaded -= OnHistoryLoaded;
        _feed.TickReceived -= OnTickReceived;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Could not load the symbol list; will retry once the feed is live")]
        public static partial void SymbolsFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "Switching to {Symbol} failed")]
        public static partial void SwitchFailed(ILogger logger, string symbol, Exception exception);
    }
}
