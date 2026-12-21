using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LastDigit.Core;
using Microsoft.Extensions.Logging;

namespace LastDigit.Presentation;

/// <summary>One digit in the Frequency History's legend: its newest Digit Frequency, and whether it is the Selected Digit.</summary>
public sealed partial class FrequencyLegendItem(int digit) : ObservableObject
{
    public int Digit { get; } = digit;

    /// <summary>Newest point's frequency, e.g. "10.4%"; empty until loaded.</summary>
    [ObservableProperty]
    public partial string Latest { get; internal set; } = "";

    [ObservableProperty]
    public partial bool IsSelected { get; internal set; }
}

/// <summary>
/// The Frequency History window: downloads the Day History of the bar's Symbol when it opens, keeps it current with
/// live ticks while open, and recomputes it whenever the bar's Timeline Length changes. Follows the bar's Symbol,
/// Timeline Length and Selected Digit. One instance per open window; <see cref="Dispose"/> it when the window closes,
/// which stops the download and the live updates and lets the day of ticks go.
/// </summary>
public sealed partial class FrequencyHistoryViewModel : ObservableObject, IDisposable
{
    /// <summary>Downloaded before the span, so the first minute is counted over a full Timeline Length (1000 ticks of a 2-second index).</summary>
    public static readonly TimeSpan LeadDownload = TimeSpan.FromMinutes(40);

    private readonly ITickFeed _feed;
    private readonly ITickHistorySource _source;
    private readonly IUiDispatcher _ui;
    private readonly TimeProvider _time;
    private readonly ILogger<FrequencyHistoryViewModel> _logger;

    // UI-thread state.
    private CancellationTokenSource? _download;
    private int _generation;            // bumped per download; answers of older ones are dropped
    private List<Tick>? _pending;       // live ticks that arrive while a download runs
    private Symbol? _loadingFor;        // symbol of the running download
    private bool _started;
    private bool _disposed;

    public FrequencyHistoryViewModel(
        BarViewModel bar,
        ITickFeed feed,
        ITickHistorySource source,
        IUiDispatcher ui,
        TimeProvider time,
        ILogger<FrequencyHistoryViewModel> logger)
    {
        Bar = bar;
        _feed = feed;
        _source = source;
        _ui = ui;
        _time = time;
        _logger = logger;
        Legend = [.. Enumerable.Range(0, 10).Select(d => new FrequencyLegendItem(d))];
        UpdateLegend();
    }

    /// <summary>The bar this window follows; its Timeline Length box is shown here too.</summary>
    public BarViewModel Bar { get; }

    /// <summary>Null until the Day History has arrived (and again while another symbol's loads).</summary>
    public FrequencyHistory? History { get; private set; }

    public int SelectedDigit => Bar.SelectedDigit;

    public IReadOnlyList<FrequencyLegendItem> Legend { get; }

    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial bool HasFailed { get; private set; }

    /// <summary>Raised on the UI thread whenever the chart is out of date.</summary>
    public event EventHandler? Changed;

    /// <summary>Starts following the bar and the feed, and downloads the Day History. Call once, on the UI thread.</summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started)
            return;
        _started = true;
        Bar.PropertyChanged += OnBarChanged;
        _feed.TickReceived += OnTickReceived;
        _feed.HistoryLoaded += OnHistoryLoaded;
        _ = LoadAsync();
    }

    [RelayCommand]
    private Task Retry() => LoadAsync();

    /// <summary>Clicking a legend digit selects it, as a digit cell does.</summary>
    [RelayCommand]
    private void SelectDigit(int digit) => Bar.SelectDigitCommand.Execute(digit);

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Bar.PropertyChanged -= OnBarChanged;
        _feed.TickReceived -= OnTickReceived;
        _feed.HistoryLoaded -= OnHistoryLoaded;
        _download?.Cancel();
        _download?.Dispose();
        _download = null;
        ShowHistory(null);
        _pending = null;
    }

    // ---- bar and feed events ------------------------------------------------------------------

    private void OnBarChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(BarViewModel.SelectedSymbol) when Bar.SelectedSymbol is { } symbol
                                                          && (History?.Symbol ?? _loadingFor)?.Code != symbol.Code:
                _ = LoadAsync();
                break;
            case nameof(BarViewModel.SelectedTimelineLength) when Bar.SelectedTimelineLength >= 1:
                History?.SetLength(Bar.SelectedTimelineLength);   // raises Changed → redraw
                UpdateStatus();
                break;
            case nameof(BarViewModel.SelectedDigit):
                OnPropertyChanged(nameof(SelectedDigit));
                UpdateLegend();
                Changed?.Invoke(this, EventArgs.Empty);
                break;
        }
    }

    // Feed events arrive on any thread.
    private void OnTickReceived(object? sender, TickReceived received) => _ui.Post(() =>
    {
        if (_disposed)
            return;
        if (_pending is not null)
            _pending.Add(received.Tick);
        else
            History?.Add(received.Tick);
    });

    /// <summary>After a reconnect the feed reloads its newest ticks: they fill (part of) the gap the outage left.</summary>
    private void OnHistoryLoaded(object? sender, HistoryLoaded history) => _ui.Post(() =>
    {
        if (_disposed)
            return;
        if (_pending is not null)
            _pending.AddRange(history.Ticks);
        else
            History?.Merge(history.Ticks);
    });

    private void OnHistoryChanged(object? sender, EventArgs e)
    {
        UpdateLegend();
        UpdateStatus();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // ---- download ----------------------------------------------------------------------------

    private async Task LoadAsync()
    {
        if (_disposed)
            return;
        _download?.Cancel();
        _download?.Dispose();
        _download = new CancellationTokenSource();
        var token = _download.Token;
        var generation = ++_generation;
        var symbol = Bar.SelectedSymbol;

        _loadingFor = symbol;
        _pending = [];
        ShowHistory(null);
        IsLoading = true;
        HasFailed = false;
        Status = $"Loading the last 24 h of {symbol.Code}…";

        var to = _time.GetUtcNow();
        var from = to - FrequencyHistory.DefaultSpan - LeadDownload;
        var progress = new UiProgress(this, generation, symbol);
        IReadOnlyList<Tick> ticks;
        try
        {
            ticks = await _source.GetTicksAsync(symbol, from, to, progress, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;   // closed, or replaced by a newer download
        }
        catch (Exception ex)
        {
            Log.DownloadFailed(_logger, symbol.Code, ex);
            _ui.Post(() =>
            {
                if (generation != _generation || _disposed)
                    return;
                _loadingFor = null;
                _pending = null;
                IsLoading = false;
                HasFailed = true;
                Status = $"Could not load the last 24 h of {symbol.Code}: {ex.Message}";
            });
            return;
        }

        _ui.Post(() =>
        {
            if (generation != _generation || _disposed)
                return;
            var history = new FrequencyHistory(symbol, Bar.SelectedTimelineLength);
            history.Reset(ticks);
            if (_pending is { Count: > 0 } pending)
                history.Merge(pending);
            _pending = null;
            _loadingFor = null;
            IsLoading = false;
            ShowHistory(history);
        });
    }

    // ---- helpers ----------------------------------------------------------------------------

    private void ShowHistory(FrequencyHistory? history)
    {
        if (History is not null)
            History.Changed -= OnHistoryChanged;
        History = history;
        if (history is not null)
            history.Changed += OnHistoryChanged;
        OnPropertyChanged(nameof(History));
        OnHistoryChanged(this, EventArgs.Empty);
    }

    private void UpdateLegend()
    {
        var newest = History?.Points is { Count: > 0 } points ? points[^1] : null;
        foreach (var item in Legend)
        {
            item.IsSelected = item.Digit == Bar.SelectedDigit;
            item.Latest = newest is null ? "" : $"{newest.Percentages[item.Digit]:0.0}%";
        }
    }

    private void UpdateStatus()
    {
        if (History is not { } history)
            return;   // loading or failed: those set their own text
        Status = history.Points.Count == 0
            ? $"No ticks of {history.Symbol.Code} in the last 24 h"
            : $"{history.Symbol.Code} · last 24 h · each minute's frequencies over its newest {history.Length} ticks";
    }

    /// <summary>Reports download progress on the UI thread, for as long as that download is the current one.</summary>
    private sealed class UiProgress(FrequencyHistoryViewModel owner, int generation, Symbol symbol) : IProgress<int>
    {
        public void Report(int value) => owner._ui.Post(() =>
        {
            if (generation == owner._generation && owner.IsLoading)
                owner.Status = $"Loading the last 24 h of {symbol.Code}… {value:N0} ticks";
        });
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Downloading the Day History of {Symbol} failed")]
        public static partial void DownloadFailed(ILogger logger, string symbol, Exception exception);
    }
}
