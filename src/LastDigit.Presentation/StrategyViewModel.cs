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
/// <item>Over/Under: Over 2 when 0–2 are the least frequent digits, Under 7 when 7–9 are.</item>
/// <item>Model (docs/specs/model-strategy.md): any Tick buys the priced Contract that the chosen model of the digit
/// study gives the best expected profit, if that is at least the Minimum Edge of the Stake. Only on a Demo Account
/// unless the model is trusted.</item>
/// <item>Low Frequency: at most one Differs Contract per 8-hour Trading Block, from the block's random moment on, on the
/// Least Frequent Digit over its own Timeline Length when its Digit Frequency is at or below the Frequency Threshold.
/// The blocks replace the Waiting Time.</item>
/// </list>
/// Double and Digit Drought buy a Contract of the chosen type (Differs or Matches). While the feed is not live it pauses (buys nothing) and
/// goes on when ticks return. It stops on Stop, when Trade Mode goes off, the Symbol changes, the feed stays not live for
/// over <see cref="NotLiveGrace"/>, the Loss Limit is reached, or the window closes. One instance per open window; <see cref="Dispose"/> it when the window closes. UI thread only.
/// </summary>
public sealed partial class StrategyViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan MinWaitingTime = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan MaxWaitingTime = TimeSpan.FromHours(24);

    /// <summary>How long the feed may stay not live (a quiet spell, a reconnect) before the Strategy Run stops.</summary>
    public static readonly TimeSpan NotLiveGrace = TimeSpan.FromMinutes(1);

    /// <summary>Why Start is refused on a Real Account for a model that hasn't passed the gate (story 41).</summary>
    public const string DemoOnly = "Demo only: this model has not beaten the Break-even Rate";

    /// <summary>Why it is refused for a model that passed the gate, but whose test log-loss a simpler model matched.</summary>
    public const string DemoOnlyNotBetter = "Demo only: a simpler model did as well as this one";

    private const decimal MaxMinimumEdge = 50m;

    private readonly BarViewModel _bar;
    private readonly IContractRecorder _recorder;
    private readonly ISettingsStore _settings;
    private readonly IFolderOpener _folders;
    private readonly IUiDispatcher _ui;
    private readonly TimeProvider _time;
    private readonly ILogger<StrategyViewModel> _logger;
    private readonly IPayoutTableSource _payoutTables;
    private readonly IReadOnlyList<IDigitModel> _models;   // every model the study saved; freed on Dispose
    private string _modelKind = "";                         // the chosen model, by kind
    private IReadOnlyDictionary<DigitContract, decimal> _payouts = new Dictionary<DigitContract, decimal>();
    private string _payoutsSymbol = "";                     // whose payout table _payouts is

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
    private decimal _minimumEdge;              // the Minimum Edge, as a share of the Stake
    private IDigitModel? _runModel;            // the Model Strategy's model for this Strategy Run
    private readonly Random _random;           // draws the Low Frequency Strategy's random moments
    private readonly FrequencyThresholdTable _thresholds = new();
    private TradingBlocks? _blocks;            // the Low Frequency Strategy's blocks for this Strategy Run
    private int _runTimelineLength;            // and its Timeline Length and Frequency Threshold
    private decimal _runThreshold;
    private DateTimeOffset? _loggedMoment;

    public StrategyViewModel(
        BarViewModel bar,
        TradeModeViewModel trade,
        IContractRecorder recorder,
        ISettingsStore settings,
        IFolderOpener folders,
        IUiDispatcher ui,
        TimeProvider time,
        ILogger<StrategyViewModel> logger,
        IDigitModelSource models,
        IPayoutTableSource payoutTables,
        Random? random = null)
    {
        _bar = bar;
        Trade = trade;
        _recorder = recorder;
        _settings = settings;
        _folders = folders;
        _ui = ui;
        _time = time;
        _logger = logger;
        _payoutTables = payoutTables;
        _models = models.Load();
        _random = random ?? new Random();
        RestoreSettings();
        _bar.Timeline.Changed += OnTimelineChanged;
        _bar.PropertyChanged += OnBarChanged;
        Trade.PropertyChanged += OnTradeChanged;
        Validate();
    }

    /// <summary>Trade Mode, for the Active Account's badge.</summary>
    public TradeModeViewModel Trade { get; }

    public bool IsTradeModeOff => !Trade.IsOn;

    /// <summary>The Durations to choose from: 1 to 10, or for the Model Strategy those its models cover.</summary>
    public IReadOnlyList<int> Durations => IsModelStrategy
        ? [.. ModelsForSymbol.Select(m => m.Description.Duration).Distinct().Order()]
        : [.. Enumerable.Range(1, 10)];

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
                OnPropertyChanged(nameof(IsModelStrategy));
                OnPropertyChanged(nameof(IsLowFrequencyStrategy));
                OnPropertyChanged(nameof(IsWaitingTimeUsed));
                OnDurationsChanged();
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

    public bool IsModelStrategy => Strategy == StrategyKind.Model;

    public bool IsLowFrequencyStrategy => Strategy == StrategyKind.LowFrequency;

    /// <summary>Whether the Waiting Time applies: not to the Low Frequency Strategy, whose Trading Blocks replace it.</summary>
    public bool IsWaitingTimeUsed => !IsLowFrequencyStrategy;

    /// <summary>One line on what the chosen Strategy buys, beside the combo box.</summary>
    public string StrategyHint => Strategy switch
    {
        StrategyKind.DigitDrought => "buys the least frequent digit unless it is a Jump Landing",
        StrategyKind.OverUnder => "buys Over 2 when 0–2 are the least frequent digits, Under 7 when 7–9 are",
        StrategyKind.Model => "buys the Contract its model gives the best expected profit, if it clears the Minimum Edge",
        StrategyKind.LowFrequency => "buys Differs on the least frequent digit, at most once per 8-hour UTC block, from a random moment on",
        _ => "buys the least frequent digit when a tick ends in it after a Double",
    };

    /// <summary>Whether the Differs/Matches toggle applies: not to Over/Under or Model, which pick the type themselves.</summary>
    public bool IsContractTypeChoosable => Strategy is StrategyKind.Double or StrategyKind.DigitDrought;

    // ---- the Model Strategy's model and Minimum Edge ------------------------------------------------

    /// <summary>The models for the Volatility index and Duration, simplest first, as the study's ladder.</summary>
    private IReadOnlyList<IDigitModel> FittingModels => [.. ModelsForSymbol.Where(m => m.Description.Duration == Duration)];

    /// <summary>The models trained on the bar's Volatility index.</summary>
    private IEnumerable<IDigitModel> ModelsForSymbol => _models.Where(m => m.Description.SymbolCode == _bar.SelectedSymbol.Code);

    /// <summary>The models to choose from, by their titles; empty when none fits.</summary>
    public IReadOnlyList<string> ModelTitles => [.. FittingModels.Select(m => m.Description.Title)];

    /// <summary>The chosen model as a position in <see cref="ModelTitles"/>: the remembered one, else the first.</summary>
    public int ModelIndex
    {
        get
        {
            var fitting = FittingModels;
            var chosen = fitting.ToList().FindIndex(m => m.Description.Kind == _modelKind);
            return chosen >= 0 ? chosen : fitting.Count > 0 ? 0 : -1;
        }
        set
        {
            var fitting = FittingModels;
            if (!IsRunning && value >= 0 && value < fitting.Count)
                _modelKind = fitting[value].Description.Kind;
            OnModelsChanged();
        }
    }

    private IDigitModel? ChosenModel => ModelIndex is var i and >= 0 ? FittingModels[i] : null;

    /// <summary>The chosen model's gate result, and whether it may trade on a Real Account.</summary>
    public string ModelText => ChosenModel?.Description is { } d
        ? $"the gate {d.Gate.Text}" + (d.Trusted ? ": trusted on any Account" : " · Demo only")
        : "";

    /// <summary>The expected profit, in % of the Stake, the Model Strategy requires before it buys: 0 to 50.</summary>
    [ObservableProperty]
    public partial string MinimumEdge { get; set; } = "1";

    /// <summary>The Durations to choose from changed: for the Model Strategy, keep the Duration among them.</summary>
    private void OnDurationsChanged()
    {
        OnPropertyChanged(nameof(Durations));
        if (IsModelStrategy && Durations is [var first, ..] && !Durations.Contains(Duration))
            Duration = first;
        OnModelsChanged();
    }

    private void OnModelsChanged()
    {
        OnPropertyChanged(nameof(ModelTitles));
        OnPropertyChanged(nameof(ModelIndex));
        OnPropertyChanged(nameof(ModelText));
        Validate();
    }

    /// <summary>The payout table of the Volatility index: read when the index changes, and again at each Start.</summary>
    private IReadOnlyDictionary<DigitContract, decimal> Payouts
    {
        get
        {
            if (_bar.SelectedSymbol.Code != _payoutsSymbol)
                ReloadPayouts();
            return _payouts;
        }
    }

    /// <summary>Reads the payout table again, e.g. after <c>digitstudy payouts</c> priced more Contracts.</summary>
    private void ReloadPayouts()
    {
        _payoutsSymbol = _bar.SelectedSymbol.Code;
        _payouts = _payoutTables.Load(_payoutsSymbol);
    }

    // ---- the Low Frequency Strategy's Timeline Length and Frequency Threshold -----------------------

    public IReadOnlyList<int> TimelineLengths => _bar.TimelineLengths;

    /// <summary>The Low Frequency Strategy's own Timeline Length, not the bar's.</summary>
    [ObservableProperty]
    public partial int LowFrequencyTimelineLength { get; set; } = 1000;

    /// <summary>The Frequency Threshold, in percent, for <see cref="LowFrequencyTimelineLength"/>; each length keeps its own.</summary>
    [ObservableProperty]
    public partial string FrequencyThreshold { get; set; } = "7.5";

    partial void OnLowFrequencyTimelineLengthChanged(int value) => FrequencyThreshold = _thresholds.Text(value);

    partial void OnFrequencyThresholdChanged(string value)
    {
        if (FrequencyThresholdTable.TryParse(value, out var percent))
            _thresholds[LowFrequencyTimelineLength] = percent;
        Validate();
    }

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
        if (IsModelStrategy)
            ReloadPayouts();
        Validate();
        if (!CanStart)
            return;
        SaveSettings();
        _runModel = IsModelStrategy ? ChosenModel : null;
        _blocks = IsLowFrequencyStrategy ? new TradingBlocks(_random, _time.GetUtcNow()) : null;
        _runTimelineLength = LowFrequencyTimelineLength;
        _runThreshold = _thresholds[LowFrequencyTimelineLength];
        _loggedMoment = null;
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
        var buys = Strategy switch
        {
            StrategyKind.OverUnder => "Over 2 / Under 7",
            StrategyKind.LowFrequency => $"Differs, Timeline Length {_runTimelineLength}, Frequency Threshold {_thresholds.Text(_runTimelineLength)}%, one per 8-hour block",
            StrategyKind.Model => $"{_runModel!.Description.Title} ({_runModel.Description.Kind}, the gate {_runModel.Description.Gate.Text}), Minimum Edge {_minimumEdge:P1}",
            _ => ContractTypeText,
        };
        Log.Started(_logger, StrategyNames.Of(Strategy), buys, _baseStake, Duration, WaitAfterContract, _lossLimit, WinCompounding,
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
        foreach (var model in _models)
            model.Dispose();
    }

    // ---- reacting to the bar, Trade Mode and the settings ----------------------------------------

    partial void OnIsMatchesChanged(bool value) => Validate();
    partial void OnBaseStakeChanged(string value) => Validate();
    partial void OnWaitingTimeChanged(string value) => Validate();
    partial void OnWaitingUnitChanged(WaitingUnit value) => Validate();
    partial void OnLossLimitEnabledChanged(bool value) => Validate();
    partial void OnLossLimitChanged(string value) => Validate();
    partial void OnDurationChanged(int value) => OnModelsChanged();
    partial void OnMinimumEdgeChanged(string value) => Validate();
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
        if (e.PropertyName is nameof(TradeModeViewModel.IsReal) or nameof(TradeModeViewModel.ActiveAccount))
        {
            Validate();   // the Demo lock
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
                OnDurationsChanged();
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
            StrategyKind.Model => ModelPrediction(),
            StrategyKind.LowFrequency => LowFrequencyPrediction(),
            StrategyKind.DigitDrought => DigitDroughtDigit() is { } d ? new Prediction(ChosenType, d) : null,
            _ => DoubleDigit() is { } d ? new Prediction(ChosenType, d) : null,
        };
        if (prediction is null)
            return;
        _ = BuyAsync(new ContractOrder(_bar.SelectedSymbol.Code, prediction.Type, prediction.Digit, Duration, _nextStake));
    }

    /// <summary>What a Strategy wants to buy on this Tick: the contract type and the predicted digit.</summary>
    private sealed record Prediction(ContractType Type, int Digit);

    /// <summary>
    /// The Model Strategy's Contract for the newest Tick, or null: the model's probabilities from the features of the
    /// bar's Ticks up to it, and the priced Contract with the best expected profit if that clears the Minimum Edge.
    /// </summary>
    private Prediction? ModelPrediction()
    {
        if (_runModel is not { } model)
            return null;
        var ticks = _bar.Timeline.Ticks;
        if (ticks.Count == 0)
            return null;
        IReadOnlyList<double> probabilities;
        try
        {
            probabilities = model.Predict(ModelFeatures.Compute(ticks, ticks.Count - 1, _bar.SelectedSymbol.PipSize));
        }
        catch (Exception ex)
        {
            // Only the kind of error: ONNX Runtime's message can name the model's path, and so the user's folder.
            Log.ModelFailed(_logger, ex.GetType().Name);
            StopRun($"The model failed ({ex.GetType().Name}).");
            return null;
        }
        if (ContractChoices.Best(probabilities, Payouts, Duration) is not { } best || (decimal)best.ExpectedProfit < _minimumEdge)
            return null;
        Log.ModelChose(_logger, best.Contract.ToString(), Percent(best.WinProbability),
            (best.ExpectedProfit >= 0 ? "+" : "−") + Percent(Math.Abs(best.ExpectedProfit)));
        return new Prediction(best.Contract.Type, best.Contract.Digit);
    }

    /// <summary>
    /// The Low Frequency Strategy's Contract for the newest Tick, or null: none before the block's random moment or once
    /// the block is used; then Differs on the Least Frequent Digit if its Digit Frequency is at or below the threshold.
    /// Buying uses up the block, also when Deriv rejects the buy.
    /// </summary>
    private Prediction? LowFrequencyPrediction()
    {
        if (_blocks is not { } blocks)
            return null;
        var now = _time.GetUtcNow();
        LogMoment(blocks, now);
        if (!blocks.MayBuy(now))
            return null;
        var ticks = _bar.Timeline.Ticks;
        if (StrategyRules.LowFrequencyDigit(ticks, 0, ticks.Count - 1, _runTimelineLength, _runThreshold) is not { } digit)
            return null;
        blocks.Use(now);
        return new Prediction(ContractType.Differs, digit);
    }

    /// <summary>Logs each Trading Block's random moment once, when first seen.</summary>
    private void LogMoment(TradingBlocks blocks, DateTimeOffset now)
    {
        var moment = blocks.MomentOf(now);
        if (_loggedMoment == moment)
            return;
        _loggedMoment = moment;
        Log.BlockMoment(_logger, TradingBlocks.BlockStart(now).UtcDateTime, moment.UtcDateTime);
    }

    /// <summary>The wait after each Contract: none for the Low Frequency Strategy, whose blocks space its Contracts.</summary>
    private TimeSpan WaitAfterContract => IsLowFrequencyStrategy ? TimeSpan.Zero : _waitingTime;

    private static string Percent(double share) => (share * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    /// <summary>The Differs/Matches toggle's contract type, used by the Double and Digit Drought Strategies.</summary>
    private ContractType ChosenType => IsMatches ? ContractType.Matches : ContractType.Differs;

    /// <summary>
    /// The Over/Under Strategy's Contract for the newest Tick, or null: Over 2 when 0, 1 and 2 are each less frequent
    /// than every other digit over the newest Timeline Length Ticks, Under 7 when 7, 8 and 9 are. A tie fails.
    /// </summary>
    private Prediction? OverUnderPrediction()
    {
        var ticks = _bar.Timeline.Ticks;
        return StrategyRules.OverUnder(ticks, 0, ticks.Count - 1, _bar.SelectedTimelineLength) is { } pick
            ? new Prediction(pick.Type, pick.Digit)
            : null;
    }

    /// <summary>
    /// The Double Strategy's digit for the newest Tick, or null. The Ticks before the new one are judged, so the new
    /// Tick doesn't count against the digit it ends in.
    /// </summary>
    private int? DoubleDigit()
    {
        var ticks = _bar.Timeline.Ticks;
        return ticks.Count == 0 ? null : StrategyRules.DoubleDigit(ticks, 0, ticks.Count - 1, _bar.SelectedTimelineLength, MinimumAbsence);
    }

    /// <summary>The Digit Drought Strategy's digit after the newest Tick, or null when it is a Jump Landing.</summary>
    private int? DigitDroughtDigit()
    {
        var ticks = _bar.Timeline.Ticks;
        return StrategyRules.DigitDroughtDigit(ticks, 0, ticks.Count - 1, _bar.SelectedTimelineLength, AveragePeriod);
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
        _nextAllowedAt = from + WaitAfterContract;

        if (outcome.Result == ContractResult.Unknown)
            StopRun($"A Contract's result is unknown: {outcome.Reason}");
        else if (_lossLimit is { } limit && NetProfit <= -limit)
            StopRun($"The Loss Limit of {limit.ToString("0.00", CultureInfo.InvariantCulture)} was reached (net {NetProfitText}).");
        UpdateState();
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
        if (_blocks is { } blocks)
        {
            StateText = blocks.IsUsed(now)
                ? $"Done for this block · the next starts at {(TradingBlocks.BlockStart(now) + TradingBlocks.Length).ToLocalTime():HH:mm}"
                : now < blocks.MomentOf(now)
                    ? $"Waiting for this block's random moment, {blocks.MomentOf(now).ToLocalTime():HH:mm:ss}"
                    : $"Watching for a digit at or below {_thresholds.Text(_runTimelineLength)}%";
            return;
        }
        StateText = _nextAllowedAt is { } at && now < at
            ? $"Waiting until {at.ToLocalTime():HH:mm:ss}"
            : IsModelStrategy ? "Watching for an edge" : "Watching for the Least Frequent Digit";
    }

    private void Validate()
    {
        var error = "";
        if (!TryParseAmount(BaseStake, out var stake) || stake <= 0)
            error = "Enter a Base Stake above 0.";
        else if (Cents(stake) != stake)
            error = "The Base Stake can have at most two decimals.";
        else if (IsWaitingTimeUsed && (!TryParseAmount(WaitingTime, out var waiting) || waiting <= 0))
            error = "Enter a Waiting Time.";
        else if (IsWaitingTimeUsed && WaitingSpan(Amount(WaitingTime)) is var span && (span < MinWaitingTime || span > MaxWaitingTime))
            error = "The Waiting Time must be from 1 minute to 24 hours.";
        else if (IsLowFrequencyStrategy && !TimelineLengths.Contains(LowFrequencyTimelineLength))
            error = "Choose a Timeline Length.";
        else if (IsLowFrequencyStrategy && !FrequencyThresholdTable.TryParse(FrequencyThreshold, out _))
            error = "The Frequency Threshold must be above 0% and below 100%.";
        else if (Duration is < 1 or > 10)
            error = "The Duration must be from 1 to 10 ticks.";
        else if (MinimumAbsence is < 5 or > 10)
            error = "The Minimum Absence must be from 5 to 10 ticks.";
        else if (!Periods.Contains(AveragePeriod))
            error = "The Average Period must be 3, 5, 10 or 20.";
        else if (LossLimitEnabled && (!TryParseAmount(LossLimit, out var limit) || limit <= 0))
            error = "Enter a Loss Limit above 0, or switch it off.";
        else if (IsModelStrategy)
            error = ModelError();

        if (error.Length == 0)
        {
            _baseStake = stake;
            TryParseAmount(WaitingTime, out var value);
            _waitingTime = WaitingSpan(value);
            _lossLimit = LossLimitEnabled && TryParseAmount(LossLimit, out var l) ? l : null;
            TryParseAmount(MinimumEdge, out var percent);
            _minimumEdge = percent / 100m;
        }
        ValidationError = error;
        OnPropertyChanged(nameof(CanStart));
    }

    /// <summary>Why the Model Strategy can't start with these settings; empty when it can.</summary>
    private string ModelError()
    {
        var symbol = _bar.SelectedSymbol.Code;
        if (!TryParseAmount(MinimumEdge, out var edge) || edge > MaxMinimumEdge)
            return "The Minimum Edge must be from 0% to 50%.";
        if (ChosenModel is not { } model)
            return $"No model fits {symbol} at Duration {Duration}: run the digit study (digitstudy report).";
        if (!Payouts.Keys.Any(c => c.Duration == Duration))
            return $"No payouts for {symbol} at Duration {Duration}: run digitstudy payouts.";
        if (!model.Description.Trusted && Trade.IsReal)
            return model.Description.Gate.Passed ? DemoOnlyNotBetter : DemoOnly;
        return "";
    }

    private TimeSpan WaitingSpan(decimal value)
    {
        var minutes = (double)value * (WaitingUnit == WaitingUnit.Hours ? 60 : 1);
        return minutes > MaxWaitingTime.TotalMinutes * 2 ? MaxWaitingTime * 2 : TimeSpan.FromMinutes(minutes);
    }

    private static decimal Amount(string text) => TryParseAmount(text, out var value) ? value : 0m;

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
        MinimumEdge = _settings.GetString(SettingKeys.StrategyMinimumEdge) ?? MinimumEdge;
        _modelKind = _settings.GetString(SettingKeys.StrategyModel) ?? "";
        _thresholds.Restore(_settings);
        if (int.TryParse(_settings.GetString(SettingKeys.StrategyLowFrequencyTimelineLength), CultureInfo.InvariantCulture, out var length)
            && TimelineLengths.Contains(length))
            LowFrequencyTimelineLength = length;
        FrequencyThreshold = _thresholds.Text(LowFrequencyTimelineLength);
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
        _settings.SetString(SettingKeys.StrategyMinimumEdge, MinimumEdge.Trim());
        if (ChosenModel is { } model)
            _settings.SetString(SettingKeys.StrategyModel, model.Description.Kind);
        _settings.SetString(SettingKeys.StrategyLowFrequencyTimelineLength, LowFrequencyTimelineLength.ToString(CultureInfo.InvariantCulture));
        _thresholds.Save(_settings);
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

        [LoggerMessage(Level = LogLevel.Information,
            Message = "Model Strategy chose {Contract}: probability {Probability}, expected profit {ExpectedProfit} of the Stake")]
        public static partial void ModelChose(ILogger logger, string contract, string probability, string expectedProfit);

        [LoggerMessage(Level = LogLevel.Error, Message = "The model failed ({Error}): the Strategy stops")]
        public static partial void ModelFailed(ILogger logger, string error);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "Low Frequency Strategy: the Trading Block from {Block:yyyy-MM-dd HH:mm} UTC has its random moment at {Moment:HH:mm:ss} UTC")]
        public static partial void BlockMoment(ILogger logger, DateTime block, DateTime moment);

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
