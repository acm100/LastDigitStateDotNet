using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LastDigit.Core;
using Microsoft.Extensions.Logging;

namespace LastDigit.Presentation;

public enum WaitingUnit
{
    Minutes,
    Hours,
}

/// <summary>
/// The Strategy window (docs/specs/strategy.md). While running, every live Tick of the bar's Tick Window is checked once
/// the Waiting Time has passed and no Contract is open, by the chosen Strategy:
/// <list type="bullet">
/// <item>Double: a Tick whose Last Digit is the Least Frequent Digit, while that digit has a Double and has been absent
/// for at least the Minimum Absence, buys on that digit. All three are judged on the Timeline Length Ticks before it.</item>
/// <item>Digit Drought: any Tick buys on the Least Frequent Digit over the newest Timeline Length Ticks, unless that
/// digit is a Jump Landing at the Strategy's own Average Period.</item>
/// </list>
/// Both buy a Contract of the chosen type (Differs or Matches). While the feed is not live it pauses (buys nothing) and
/// goes on when ticks return. It stops on Stop, when Trade Mode goes off, the Symbol changes, the feed stays not live for
/// over <see cref="NotLiveGrace"/>, the Loss Limit is reached, or the window closes. One instance per open window; <see cref="Dispose"/> it when the window closes. UI thread only.
/// </summary>
public sealed partial class StrategyViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan MinWaitingTime = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan MaxWaitingTime = TimeSpan.FromHours(24);

    /// <summary>How long the feed may stay not live (a quiet spell, a reconnect) before the Strategy Run stops.</summary>
    public static readonly TimeSpan NotLiveGrace = TimeSpan.FromMinutes(1);

    private readonly BarViewModel _bar;
    private readonly IContractRecorder _recorder;
    private readonly ISettingsStore _settings;
    private readonly IFolderOpener _folders;
    private readonly IUiDispatcher _ui;
    private readonly TimeProvider _time;
    private readonly ILogger<StrategyViewModel> _logger;

    // State of the current Strategy Run.
    private decimal _baseStake;
    private TimeSpan _waitingTime;
    private decimal? _lossLimit;
    private decimal _nextStake;
    private DateTimeOffset? _nextAllowedAt;   // null: no Contract yet in this Strategy Run
    private bool _disposed;
    private string _runSymbol = "";           // the Symbol the Strategy Run started on
    private StrategyKind _strategy;
    private ITimer? _notLiveTimer;            // running while paused: stops the run when the grace runs out

    public StrategyViewModel(
        BarViewModel bar,
        TradeModeViewModel trade,
        IContractRecorder recorder,
        ISettingsStore settings,
        IFolderOpener folders,
        IUiDispatcher ui,
        TimeProvider time,
        ILogger<StrategyViewModel> logger)
    {
        _bar = bar;
        Trade = trade;
        _recorder = recorder;
        _settings = settings;
        _folders = folders;
        _ui = ui;
        _time = time;
        _logger = logger;
        RestoreSettings();
        _bar.Timeline.Changed += OnTimelineChanged;
        _bar.PropertyChanged += OnBarChanged;
        Trade.PropertyChanged += OnTradeChanged;
        Validate();
    }

    /// <summary>Trade Mode, for the Active Account's badge.</summary>
    public TradeModeViewModel Trade { get; }

    public bool IsTradeModeOff => !Trade.IsOn;

    public IReadOnlyList<int> Durations { get; } = [.. Enumerable.Range(1, 10)];

    public IReadOnlyList<WaitingUnit> WaitingUnits { get; } = [WaitingUnit.Minutes, WaitingUnit.Hours];

    public IReadOnlyList<int> Absences { get; } = [.. Enumerable.Range(5, 6)];

    /// <summary>The Strategies by name, in <see cref="StrategyKind"/> order, for the combo box.</summary>
    public IReadOnlyList<string> StrategyNameList { get; } = [.. Enum.GetValues<StrategyKind>().Select(StrategyNames.Of)];

    /// <summary>Average Periods the Digit Drought Strategy can use, as in the Jump Volatility view.</summary>
    public IReadOnlyList<int> Periods { get; } = [3, JumpVolatility.DefaultPeriod, 10, 20];

    // ---- settings -------------------------------------------------------------------------------

    /// <summary>Which Strategy buys. It can't change during a Strategy Run: such a change is refused.</summary>
    public StrategyKind Strategy
    {
        get => _strategy;
        set
        {
            if (!IsRunning && Enum.IsDefined(value) && SetProperty(ref _strategy, value))
            {
                OnPropertyChanged(nameof(StrategyIndex));
                OnPropertyChanged(nameof(IsDoubleStrategy));
                OnPropertyChanged(nameof(IsDigitDroughtStrategy));
                OnPropertyChanged(nameof(IsContractTypeChoosable));
                OnPropertyChanged(nameof(StrategyHint));
                return;
            }
            OnPropertyChanged();   // let a picker that moved snap back
            OnPropertyChanged(nameof(StrategyIndex));
        }
    }

    /// <summary><see cref="Strategy"/> as a position in <see cref="StrategyNameList"/>, for the combo box.</summary>
    public int StrategyIndex
    {
        get => (int)Strategy;
        set
        {
            if (value >= 0)
                Strategy = (StrategyKind)value;
        }
    }

    public bool IsDoubleStrategy => Strategy == StrategyKind.Double;

    public bool IsDigitDroughtStrategy => Strategy == StrategyKind.DigitDrought;

    /// <summary>One line on what the chosen Strategy buys, beside the combo box.</summary>
    public string StrategyHint => Strategy switch
    {
        StrategyKind.DigitDrought => "buys the least frequent digit unless it is a Jump Landing",
        StrategyKind.OverUnder => "buys Over 2 when 0–2 are the least frequent digits, Under 7 when 7–9 are",
        _ => "buys the least frequent digit when a tick ends in it after a Double",
    };

    /// <summary>Whether the Differs/Matches toggle applies: not to the Over/Under Strategy, whose condition picks the type.</summary>
    public bool IsContractTypeChoosable => Strategy != StrategyKind.OverUnder;

    /// <summary>The Digit Drought Strategy's Average Period for its Jump Landings: 3, 5, 10 or 20.</summary>
    [ObservableProperty]
    public partial int AveragePeriod { get; set; } = JumpVolatility.DefaultPeriod;

    /// <summary>The Differs/Matches toggle: true buys Matches.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ContractTypeText))]
    public partial bool IsMatches { get; set; }

    public string ContractTypeText => IsMatches ? "Matches" : "Differs";

    [ObservableProperty]
    public partial string BaseStake { get; set; } = "1.00";

    [ObservableProperty]
    public partial bool WinCompounding { get; set; }

    /// <summary>How many Ticks right before the trigger must not end in the digit: 5 to 10.</summary>
    [ObservableProperty]
    public partial int MinimumAbsence { get; set; } = 5;

    [ObservableProperty]
    public partial int Duration { get; set; } = 1;

    [ObservableProperty]
    public partial string WaitingTime { get; set; } = "5";

    [ObservableProperty]
    public partial WaitingUnit WaitingUnit { get; set; } = WaitingUnit.Minutes;

    [ObservableProperty]
    public partial bool LossLimitEnabled { get; set; } = true;

    [ObservableProperty]
    public partial string LossLimit { get; set; } = "10.00";

    /// <summary>Why the settings can't be used; empty when they can.</summary>
    [ObservableProperty]
    public partial string ValidationError { get; private set; } = "";

    // ---- state ------------------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStart), nameof(AreSettingsEditable))]
    public partial bool IsRunning { get; private set; }

    public bool AreSettingsEditable => !IsRunning;

    public bool CanStart => !IsRunning && Trade.IsOn && !Trade.HasOpenContract && _bar.Status == FeedStatus.Live
                            && ValidationError.Length == 0;

    /// <summary>What the Strategy is doing, in a few words.</summary>
    [ObservableProperty]
    public partial string StateText { get; private set; } = "Stopped";

    /// <summary>Why the last Strategy Run stopped; empty while running or before the first.</summary>
    [ObservableProperty]
    public partial string StopReason { get; private set; } = "";

    // ---- results of the Strategy Run -----------------------------------------------------------

    [ObservableProperty]
    public partial int Wins { get; private set; }

    [ObservableProperty]
    public partial int Losses { get; private set; }

    [ObservableProperty]
    public partial int Rejections { get; private set; }

    /// <summary>Contracts whose result never arrived: maybe bought, maybe not (see the Deriv statement).</summary>
    [ObservableProperty]
    public partial int Unknowns { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NetProfitText))]
    public partial decimal NetProfit { get; private set; }

    public string NetProfitText => (NetProfit >= 0 ? "+" : "−") + Math.Abs(NetProfit).ToString("0.00", CultureInfo.InvariantCulture);

    [ObservableProperty]
    public partial string WinRateText { get; private set; } = "—";

    /// <summary>The Stake the next Contract will use.</summary>
    [ObservableProperty]
    public partial string NextStakeText { get; private set; } = "";

    /// <summary>This Strategy Run's Contracts, newest first.</summary>
    public ObservableCollection<ContractRecord> Contracts { get; } = [];

    // ---- commands -----------------------------------------------------------------------------

    [RelayCommand]
    private void Start()
    {
        Validate();
        if (!CanStart)
            return;
        SaveSettings();
        Wins = Losses = Rejections = Unknowns = 0;
        NetProfit = 0;
        WinRateText = "—";
        Contracts.Clear();
        _nextStake = _baseStake;
        _nextAllowedAt = null;   // the first Contract need not wait
        StopReason = "";
        _runSymbol = _bar.SelectedSymbol.Code;
        IsRunning = true;
        UpdateState();
        Log.Started(_logger, StrategyNames.Of(Strategy), IsContractTypeChoosable ? ContractTypeText : "Over 2 / Under 7", _baseStake, Duration, _waitingTime, _lossLimit, WinCompounding,
            Trade.ActiveAccount?.Id ?? "", _bar.SelectedSymbol.Code);
    }

    [RelayCommand]
    private void Stop() => StopRun("Stopped by you.");

    /// <summary>The Differs half of the toggle.</summary>
    [RelayCommand]
    private void ChooseDiffers()
    {
        if (!IsRunning)
            IsMatches = false;
    }

    /// <summary>The Matches half of the toggle.</summary>
    [RelayCommand]
    private void ChooseMatches()
    {
        if (!IsRunning)
            IsMatches = true;
    }

    [RelayCommand]
    private void OpenFolder()
    {
        try
        {
            _folders.Open(_recorder.Folder);
        }
        catch (Exception ex)
        {
            Log.OpenFolderFailed(_logger, ex);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        StopRun("The Strategy window was closed.");
        _disposed = true;
        _bar.Timeline.Changed -= OnTimelineChanged;
        _bar.PropertyChanged -= OnBarChanged;
        Trade.PropertyChanged -= OnTradeChanged;
    }

    // ---- reacting to the bar, Trade Mode and the settings ----------------------------------------

    partial void OnIsMatchesChanged(bool value) => Validate();
    partial void OnBaseStakeChanged(string value) => Validate();
    partial void OnWaitingTimeChanged(string value) => Validate();
    partial void OnWaitingUnitChanged(WaitingUnit value) => Validate();
    partial void OnLossLimitEnabledChanged(bool value) => Validate();
    partial void OnLossLimitChanged(string value) => Validate();
    partial void OnDurationChanged(int value) => Validate();
    partial void OnMinimumAbsenceChanged(int value) => Validate();
    partial void OnAveragePeriodChanged(int value) => Validate();

    private void OnTradeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TradeModeViewModel.HasOpenContract))
        {
            OnPropertyChanged(nameof(CanStart));
            UpdateState();
            return;
        }
        if (e.PropertyName != nameof(TradeModeViewModel.IsOn))
            return;
        if (!Trade.IsOn)
            StopRun("Trade Mode was switched off.");
        OnPropertyChanged(nameof(CanStart));
        OnPropertyChanged(nameof(IsTradeModeOff));
    }

    private void OnBarChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(BarViewModel.SelectedSymbol):
                StopRun("The Volatility index was switched.");
                break;
            case nameof(BarViewModel.Status):
                OnFeedStatus();
                OnPropertyChanged(nameof(CanStart));
                break;
        }
    }

    /// <summary>A new Tick was appended to the Tick Window: the moment to check the trigger.</summary>
    private void OnTimelineChanged(object? sender, TimelineChangeKind kind)
    {
        if (kind != TimelineChangeKind.Appended || !IsRunning)
            return;
        OnFeedStatus();
        if (!IsRunning || _bar.Status != FeedStatus.Live)
            return;
        UpdateState();
        if (Trade.HasOpenContract || !Trade.IsOn || _nextAllowedAt is { } at && _time.GetUtcNow() < at)
            return;

        var prediction = Strategy switch
        {
            StrategyKind.OverUnder => OverUnderPrediction(),
            StrategyKind.DigitDrought => DigitDroughtDigit() is { } d ? new Prediction(ChosenType, d) : null,
            _ => DoubleDigit() is { } d ? new Prediction(ChosenType, d) : null,
        };
        if (prediction is null)
            return;
        _ = BuyAsync(new ContractOrder(_bar.SelectedSymbol.Code, prediction.Type, prediction.Digit, Duration, _nextStake));
    }

    /// <summary>What a Strategy wants to buy on this Tick: the contract type and the predicted digit.</summary>
    private sealed record Prediction(ContractType Type, int Digit);

    /// <summary>The Differs/Matches toggle's contract type, used by the Double and Digit Drought Strategies.</summary>
    private ContractType ChosenType => IsMatches ? ContractType.Matches : ContractType.Differs;

    /// <summary>
    /// The Over/Under Strategy's Contract for the newest Tick, or null: Over 2 when 0, 1 and 2 are each less frequent
    /// than every other digit over the newest Timeline Length Ticks, Under 7 when 7, 8 and 9 are. A tie fails.
    /// </summary>
    private Prediction? OverUnderPrediction()
    {
        var ticks = _bar.Timeline.Ticks;
        var newest = Math.Min(_bar.SelectedTimelineLength, ticks.Count);
        if (newest == 0)
            return null;
        var counts = DigitCounts(ticks, ticks.Count - newest, ticks.Count);
        if (AreLeastFrequent(counts, 0, 2))
            return new Prediction(ContractType.Over, 2);
        if (AreLeastFrequent(counts, 7, 9))
            return new Prediction(ContractType.Under, 7);
        return null;
    }

    /// <summary>How many Ticks in [<paramref name="from"/>, <paramref name="to"/>) end in each digit 0–9.</summary>
    private static int[] DigitCounts(IReadOnlyList<Tick> ticks, int from, int to)
    {
        var counts = new int[10];
        for (var i = from; i < to; i++)
            counts[ticks[i].LastDigit]++;
        return counts;
    }

    /// <summary>Whether every digit from <paramref name="first"/> to <paramref name="last"/> is less frequent than every other digit.</summary>
    private static bool AreLeastFrequent(int[] counts, int first, int last)
    {
        var mostInside = 0;
        var leastOutside = int.MaxValue;
        for (var d = 0; d < 10; d++)
        {
            if (d >= first && d <= last)
                mostInside = Math.Max(mostInside, counts[d]);
            else
                leastOutside = Math.Min(leastOutside, counts[d]);
        }
        return mostInside < leastOutside;
    }

    /// <summary>
    /// The Double Strategy's digit for the newest Tick, or null. The Ticks before the new one are judged, so the new
    /// Tick doesn't count against the digit it ends in.
    /// </summary>
    private int? DoubleDigit()
    {
        var ticks = _bar.Timeline.Ticks;
        var before = ticks.Count - 1;
        var span = Math.Min(_bar.SelectedTimelineLength, before);
        if (span < MinimumAbsence)
            return null;
        var digit = LeastFrequentDigit(ticks, before - span, before);
        return ticks[^1].LastDigit == digit
               && HasDouble(ticks, before - span, before, digit)
               && IsAbsent(ticks, before - MinimumAbsence, before, digit)
            ? digit
            : null;
    }

    /// <summary>The Digit Drought Strategy's digit after the newest Tick, or null when it is a Jump Landing.</summary>
    private int? DigitDroughtDigit()
    {
        var ticks = _bar.Timeline.Ticks;
        if (ticks.Count < 2)
            return null;
        var span = Math.Min(_bar.SelectedTimelineLength, ticks.Count);
        var digit = LeastFrequentDigit(ticks, ticks.Count - span, ticks.Count);
        return JumpVolatility.JumpLandings(ticks, AveragePeriod).Contains(digit) ? null : digit;
    }

    // ---- buying ---------------------------------------------------------------------------------

    private async Task BuyAsync(ContractOrder order)
    {
        var account = Trade.ActiveAccount!;
        var boughtAt = _time.GetUtcNow();
        var strategy = Strategy;
        Log.Buying(_logger, StrategyNames.Of(strategy), order.Type, order.Digit, order.Duration, order.Stake);

        ContractOutcome outcome;
        try
        {
            outcome = await Trade.BuyAsync(order, CancellationToken.None);
        }
        catch (Exception ex)
        {
            outcome = new ContractOutcome(ContractResult.Unknown, order.Stake, null, 0m, null, _time.GetUtcNow(), ex.Message);
        }

        // Whatever happens below, the Strategy must go on (or stop) normally: never stay stuck on this Contract.
        try
        {
            var record = new ContractRecord(boughtAt, outcome.SettledAt, account.Id, account.Kind, strategy, order.SymbolCode, order.Type,
                order.Digit, order.Duration, outcome.Stake, outcome.Payout, outcome.Profit, outcome.Result, outcome.ContractId,
                outcome.Reason);
            Log.Recorded(_logger, record.Result, record.Type, record.Digit, record.Stake, record.Profit, record.ContractId,
                record.Reason ?? "");
            Contracts.Insert(0, record);
            _recorder.Record(record);
        }
        catch (Exception ex)
        {
            Log.RecordFailed(_logger, ex);
        }
        finally
        {
            Count(outcome);
        }
    }

    /// <summary>Adds the outcome to the Strategy Run's results and decides the next Stake, wait and whether to stop.</summary>
    private void Count(ContractOutcome outcome)
    {
        switch (outcome.Result)
        {
            case ContractResult.Won:
                Wins++;
                break;
            case ContractResult.Lost:
                Losses++;
                break;
            case ContractResult.Rejected:
                Rejections++;
                break;
            default:
                Unknowns++;
                break;
        }
        NetProfit += outcome.Profit;
        WinRateText = Wins + Losses == 0 ? "—" : $"{100.0 * Wins / (Wins + Losses):0}%";

        // Win Compounding grows the Stake by the win's profit, in whole cents; anything else goes back to the Base Stake.
        _nextStake = outcome.Result == ContractResult.Won && WinCompounding
            ? Cents(outcome.Stake + outcome.Profit)
            : _baseStake;
        var now = _time.GetUtcNow();
        var from = outcome.SettledAt is { } settledAt && settledAt <= now && settledAt > now - TimeSpan.FromMinutes(1) ? settledAt : now;
        _nextAllowedAt = from + _waitingTime;

        if (outcome.Result == ContractResult.Unknown)
            StopRun($"A Contract's result is unknown: {outcome.Reason}");
        else if (_lossLimit is { } limit && NetProfit <= -limit)
            StopRun($"The Loss Limit of {limit.ToString("0.00", CultureInfo.InvariantCulture)} was reached (net {NetProfitText}).");
        UpdateState();
    }

    /// <summary>The digit with the fewest Ticks in [<paramref name="from"/>, <paramref name="to"/>); the smallest on a tie.</summary>
    private static int LeastFrequentDigit(IReadOnlyList<Tick> ticks, int from, int to)
    {
        var counts = DigitCounts(ticks, from, to);
        var least = 0;
        for (var d = 1; d < 10; d++)
        {
            if (counts[d] < counts[least])
                least = d;
        }
        return least;
    }

    /// <summary>Whether two consecutive Ticks in [<paramref name="from"/>, <paramref name="to"/>) both end in <paramref name="digit"/>.</summary>
    private static bool HasDouble(IReadOnlyList<Tick> ticks, int from, int to, int digit)
    {
        for (var i = from + 1; i < to; i++)
        {
            if (ticks[i].LastDigit == digit && ticks[i - 1].LastDigit == digit)
                return true;
        }
        return false;
    }

    /// <summary>Whether no Tick in [<paramref name="from"/>, <paramref name="to"/>) ends in <paramref name="digit"/>.</summary>
    private static bool IsAbsent(IReadOnlyList<Tick> ticks, int from, int to, int digit)
    {
        for (var i = from; i < to; i++)
        {
            if (ticks[i].LastDigit == digit)
                return false;
        }
        return true;
    }

    // ---- helpers ----------------------------------------------------------------------------

    /// <summary>
    /// Pauses while the feed is not live and resumes when it is again; a symbol switch (the feed waits for the new
    /// history before the bar announces the new symbol) stops at once, and so does a pause longer than the grace.
    /// </summary>
    private void OnFeedStatus()
    {
        if (!IsRunning)
            return;
        if (_bar.SelectedSymbol.Code != _runSymbol)
        {
            StopRun("The Volatility index was switched.");
            return;
        }
        if (_bar.Status == FeedStatus.Live)
        {
            if (_notLiveTimer is not null)
            {
                EndPause();
                Log.Resumed(_logger);
            }
        }
        else if (_notLiveTimer is null)
        {
            _notLiveTimer = _time.CreateTimer(_ => _ui.Post(OnNotLiveTooLong), null, NotLiveGrace, Timeout.InfiniteTimeSpan);
            Log.Paused(_logger);
        }
        UpdateState();
    }

    private void OnNotLiveTooLong()
    {
        if (_notLiveTimer is null || !IsRunning || _bar.Status == FeedStatus.Live)
            return;
        StopRun($"The feed was not live for over {NotLiveGrace.TotalMinutes:0} minute.");
    }

    private void EndPause()
    {
        _notLiveTimer?.Dispose();
        _notLiveTimer = null;
    }

    private void StopRun(string reason)
    {
        if (!IsRunning)
            return;
        EndPause();
        IsRunning = false;
        StopReason = reason;
        UpdateState();
        Log.Stopped(_logger, reason);
    }

    private void UpdateState()
    {
        NextStakeText = IsRunning ? _nextStake.ToString("0.00", CultureInfo.InvariantCulture) : "";
        if (!IsRunning)
        {
            StateText = Trade.HasOpenContract ? "Stopped · a Contract is still open" : "Stopped";
            return;
        }
        if (Trade.HasOpenContract)
        {
            StateText = "Contract open";
            return;
        }
        if (_bar.Status != FeedStatus.Live)
        {
            StateText = "Paused · waiting for the feed to be live";
            return;
        }
        var now = _time.GetUtcNow();
        StateText = _nextAllowedAt is { } at && now < at
            ? $"Waiting until {at.ToLocalTime():HH:mm:ss}"
            : "Watching for the Least Frequent Digit";
    }

    private void Validate()
    {
        var error = "";
        if (!TryParseAmount(BaseStake, out var stake) || stake <= 0)
            error = "Enter a Base Stake above 0.";
        else if (Cents(stake) != stake)
            error = "The Base Stake can have at most two decimals.";
        else if (!TryParseAmount(WaitingTime, out var waiting) || waiting <= 0)
            error = "Enter a Waiting Time.";
        else if (WaitingSpan(waiting) is var span && (span < MinWaitingTime || span > MaxWaitingTime))
            error = "The Waiting Time must be from 1 minute to 24 hours.";
        else if (Duration is < 1 or > 10)
            error = "The Duration must be from 1 to 10 ticks.";
        else if (MinimumAbsence is < 5 or > 10)
            error = "The Minimum Absence must be from 5 to 10 ticks.";
        else if (!Periods.Contains(AveragePeriod))
            error = "The Average Period must be 3, 5, 10 or 20.";
        else if (LossLimitEnabled && (!TryParseAmount(LossLimit, out var limit) || limit <= 0))
            error = "Enter a Loss Limit above 0, or switch it off.";

        if (error.Length == 0)
        {
            _baseStake = stake;
            TryParseAmount(WaitingTime, out var value);
            _waitingTime = WaitingSpan(value);
            _lossLimit = LossLimitEnabled && TryParseAmount(LossLimit, out var l) ? l : null;
        }
        ValidationError = error;
        OnPropertyChanged(nameof(CanStart));
    }

    private TimeSpan WaitingSpan(decimal value)
    {
        var minutes = (double)value * (WaitingUnit == WaitingUnit.Hours ? 60 : 1);
        return minutes > MaxWaitingTime.TotalMinutes * 2 ? MaxWaitingTime * 2 : TimeSpan.FromMinutes(minutes);
    }

    /// <summary>Accepts a dot or a comma as decimal separator, whatever the system's culture.</summary>
    private static bool TryParseAmount(string text, out decimal value) =>
        decimal.TryParse(text?.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);

    private static decimal Cents(decimal value) => Math.Floor(value * 100m) / 100m;

    private void RestoreSettings()
    {
        if (Enum.TryParse<StrategyKind>(_settings.GetString(SettingKeys.StrategyKind), out var strategy))
            Strategy = strategy;
        if (int.TryParse(_settings.GetString(SettingKeys.StrategyAveragePeriod), CultureInfo.InvariantCulture, out var period))
            AveragePeriod = period;
        IsMatches = _settings.GetString(SettingKeys.StrategyType) == nameof(ContractType.Matches);
        BaseStake = _settings.GetString(SettingKeys.StrategyBaseStake) ?? BaseStake;
        WinCompounding = _settings.GetString(SettingKeys.StrategyWinCompounding) == "true";
        if (int.TryParse(_settings.GetString(SettingKeys.StrategyDuration), CultureInfo.InvariantCulture, out var duration))
            Duration = duration;
        if (int.TryParse(_settings.GetString(SettingKeys.StrategyMinimumAbsence), CultureInfo.InvariantCulture, out var absence))
            MinimumAbsence = absence;
        WaitingTime = _settings.GetString(SettingKeys.StrategyWaitingTime) ?? WaitingTime;
        if (Enum.TryParse<WaitingUnit>(_settings.GetString(SettingKeys.StrategyWaitingUnit), out var unit))
            WaitingUnit = unit;
        LossLimitEnabled = _settings.GetString(SettingKeys.StrategyLossLimitEnabled) != "false";
        LossLimit = _settings.GetString(SettingKeys.StrategyLossLimit) ?? LossLimit;
    }

    private void SaveSettings()
    {
        _settings.SetString(SettingKeys.StrategyKind, Strategy.ToString());
        _settings.SetString(SettingKeys.StrategyAveragePeriod, AveragePeriod.ToString(CultureInfo.InvariantCulture));
        _settings.SetString(SettingKeys.StrategyType, IsMatches ? nameof(ContractType.Matches) : nameof(ContractType.Differs));
        _settings.SetString(SettingKeys.StrategyBaseStake, BaseStake.Trim());
        _settings.SetString(SettingKeys.StrategyWinCompounding, WinCompounding ? "true" : "false");
        _settings.SetString(SettingKeys.StrategyDuration, Duration.ToString(CultureInfo.InvariantCulture));
        _settings.SetString(SettingKeys.StrategyMinimumAbsence, MinimumAbsence.ToString(CultureInfo.InvariantCulture));
        _settings.SetString(SettingKeys.StrategyWaitingTime, WaitingTime.Trim());
        _settings.SetString(SettingKeys.StrategyWaitingUnit, WaitingUnit.ToString());
        _settings.SetString(SettingKeys.StrategyLossLimitEnabled, LossLimitEnabled ? "true" : "false");
        _settings.SetString(SettingKeys.StrategyLossLimit, LossLimit.Trim());
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "Strategy started: {Strategy}, {Type}, stake {Stake}, {Duration}t, waiting {Waiting}, loss limit {LossLimit}, compounding {Compounding}, account {Account}, {Symbol}")]
        public static partial void Started(ILogger logger, string strategy, string type, decimal stake, int duration, TimeSpan waiting, decimal? lossLimit,
            bool compounding, string account, string symbol);

        [LoggerMessage(Level = LogLevel.Information, Message = "{Strategy} Strategy buying {Type} {Digit} for {Duration}t, stake {Stake}")]
        public static partial void Buying(ILogger logger, string strategy, ContractType type, int digit, int duration, decimal stake);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "Contract {Result}: {Type} {Digit}, stake {Stake}, profit {Profit}, id {ContractId} {Reason}")]
        public static partial void Recorded(ILogger logger, ContractResult result, ContractType type, int digit, decimal stake,
            decimal profit, long? contractId, string reason);

        [LoggerMessage(Level = LogLevel.Error, Message = "Recording a Contract failed")]
        public static partial void RecordFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Information, Message = "Strategy paused: the feed is not live")]
        public static partial void Paused(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "Strategy resumed: the feed is live again")]
        public static partial void Resumed(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "Strategy stopped: {Reason}")]
        public static partial void Stopped(ILogger logger, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Opening the trades folder failed")]
        public static partial void OpenFolderFailed(ILogger logger, Exception exception);
    }
}
