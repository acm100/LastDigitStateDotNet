using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LastDigit.Core;
using Microsoft.Extensions.Logging;

namespace LastDigit.Presentation;

/// <summary>
/// The Backtest window: replays any Strategy, with the Strategy window's settings, over the Ticks the digit study
/// collected (<c>digitstudy collect</c>), and shows how it would have done. The rules are the live Strategies' own
/// (<see cref="StrategyRules"/>), replayed as the digit study does (<see cref="Backtester"/>); the Contracts are priced
/// from the study's payout table. Nothing is bought and no Login is needed. One instance per open window;
/// <see cref="Dispose"/> it when the window closes, which cancels a run. UI thread only.
/// </summary>
public sealed partial class BacktestViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan MaxWaitingTime = TimeSpan.FromHours(24);
    private const decimal MaxMinimumEdge = 50m;

    private readonly BarViewModel _bar;
    private readonly ICollectedTicks _collected;
    private readonly IPayoutTableSource _payoutTables;
    private readonly IFolderOpener _folders;
    private readonly IUiDispatcher _ui;
    private readonly TimeProvider _time;
    private readonly ILogger<BacktestViewModel> _logger;
    private readonly IReadOnlyList<IDigitModel> _models;   // every model the study saved; freed on Dispose
    private string _modelKind = "";                         // the chosen model, by kind
    private StrategyKind _strategy;
    private CancellationTokenSource? _run;
    private Task _running = Task.CompletedTask;
    private (string Symbol, DateOnly From, DateOnly To, LoadedTicks Ticks)? _cache;
    private bool _disposed;
    private readonly FrequencyThresholdTable _thresholds = new();

    public BacktestViewModel(
        BarViewModel bar,
        ICollectedTicks collected,
        IPayoutTableSource payoutTables,
        IDigitModelSource models,
        ISettingsStore settings,
        IFolderOpener folders,
        IUiDispatcher ui,
        TimeProvider time,
        ILogger<BacktestViewModel> logger)
    {
        _bar = bar;
        _collected = collected;
        _payoutTables = payoutTables;
        _folders = folders;
        _ui = ui;
        _time = time;
        _logger = logger;
        _models = models.Load();
        TimelineLength = bar.SelectedTimelineLength;
        RestoreStrategySettings(settings);
        RefreshData();
    }

    // ---- the Ticks ----------------------------------------------------------------------------------

    /// <summary>The Volatility indices with collected Ticks.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> SymbolCodes { get; private set; } = [];

    [ObservableProperty]
    public partial int SymbolIndex { get; set; } = -1;

    private string SymbolCode => SymbolIndex >= 0 && SymbolIndex < SymbolCodes.Count ? SymbolCodes[SymbolIndex] : "";

    /// <summary>The collected days of the chosen index, as yyyy-MM-dd, oldest first.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> DayTexts { get; private set; } = [];

    private IReadOnlyList<DateOnly> _days = [];

    [ObservableProperty]
    public partial int FromDayIndex { get; set; } = -1;

    [ObservableProperty]
    public partial int ToDayIndex { get; set; } = -1;

    /// <summary>Whether any Ticks were collected; if not, the window says how to collect them.</summary>
    public bool HasData => SymbolCodes.Count > 0;

    public bool HasNoData => !HasData;

    /// <summary>How to collect Ticks, shown while there are none.</summary>
    public string NoDataText =>
        $"No collected Ticks in {_collected.Folder}. Collect them with the digit study: cd research, then uv run digitstudy collect --symbol R_100 --days 30.";

    /// <summary>How many Contracts of the chosen index the payout table prices, per Duration.</summary>
    [ObservableProperty]
    public partial string PayoutText { get; private set; } = "";

    /// <summary>Scans the research folder again, e.g. after <c>digitstudy collect</c> or <c>digitstudy payouts</c>.</summary>
    [RelayCommand]
    private void RefreshData()
    {
        var keep = SymbolCode.Length > 0 ? SymbolCode : _bar.SelectedSymbol.Code;
        _cache = null;
        SymbolCodes = _collected.Symbols();
        var index = SymbolCodes.ToList().IndexOf(keep);
        SymbolIndex = index >= 0 ? index : SymbolCodes.Count > 0 ? 0 : -1;
        LoadDays();
        OnDurationsChanged();
        OnPropertyChanged(nameof(HasData));
        OnPropertyChanged(nameof(HasNoData));
    }

    partial void OnSymbolIndexChanged(int value)
    {
        LoadDays();
        OnDurationsChanged();
    }

    private void LoadDays()
    {
        _days = SymbolCode.Length > 0 ? _collected.Days(SymbolCode) : [];
        DayTexts = [.. _days.Select(d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))];
        FromDayIndex = _days.Count > 0 ? 0 : -1;
        ToDayIndex = _days.Count - 1;
        UpdatePayoutText();
        Validate();
    }

    private void UpdatePayoutText()
    {
        if (SymbolCode.Length == 0)
        {
            PayoutText = "";
            return;
        }
        var payouts = _payoutTables.Load(SymbolCode);
        var offered = DigitContract.Offered(Duration);
        var priced = offered.Count(payouts.ContainsKey);
        PayoutText = priced == offered.Count
            ? $"All {offered.Count} Contracts at {Duration} ticks are priced."
            : $"{priced} of {offered.Count} Contracts at {Duration} ticks are priced: the others count in the win rate, not in the profit. "
              + "To price them, export the payout table (Demo) in the bar, then run digitstudy payouts.";
    }

    partial void OnFromDayIndexChanged(int value) => Validate();

    partial void OnToDayIndexChanged(int value) => Validate();

    // ---- the Strategy and its settings, as in the Strategy window ---------------------------------------

    public IReadOnlyList<string> StrategyNameList { get; } = [.. Enum.GetValues<StrategyKind>().Select(StrategyNames.Of)];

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
                OnPropertyChanged(nameof(IsModelStrategy));
                OnPropertyChanged(nameof(IsRuleStrategy));
                OnPropertyChanged(nameof(IsContractTypeChoosable));
                OnPropertyChanged(nameof(IsLowFrequencyStrategy));
                OnPropertyChanged(nameof(IsWaitingTimeUsed));
                OnDurationsChanged();
                return;
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(StrategyIndex));
        }
    }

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

    /// <summary>A Strategy that counts over the Timeline Length: all but the Model Strategy.</summary>
    public bool IsRuleStrategy => !IsModelStrategy;

    public bool IsContractTypeChoosable => Strategy is StrategyKind.Double or StrategyKind.DigitDrought;

    public bool IsLowFrequencyStrategy => Strategy == StrategyKind.LowFrequency;

    /// <summary>Whether the Waiting Time applies: not to the Low Frequency Strategy, whose Trading Blocks replace it.</summary>
    public bool IsWaitingTimeUsed => !IsLowFrequencyStrategy;

    /// <summary>The Low Frequency Strategy's Frequency Threshold, in percent, for the Timeline Length; each length keeps its own.</summary>
    [ObservableProperty]
    public partial string FrequencyThreshold { get; set; } = "7.5";

    /// <summary>Draws the Low Frequency Strategy's random moments: the same seed gives the same moments and result.</summary>
    [ObservableProperty]
    public partial string Seed { get; set; } = "1";

    partial void OnTimelineLengthChanged(int value) => FrequencyThreshold = _thresholds.Text(value);

    partial void OnFrequencyThresholdChanged(string value)
    {
        if (FrequencyThresholdTable.TryParse(value, out var percent))
            _thresholds[TimelineLength] = percent;
        Validate();
    }

    partial void OnSeedChanged(string value) => Validate();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ContractTypeText))]
    public partial bool IsMatches { get; set; }

    public string ContractTypeText => IsMatches ? "Matches" : "Differs";

    [RelayCommand]
    private void ChooseDiffers()
    {
        if (!IsRunning)
            IsMatches = false;
    }

    [RelayCommand]
    private void ChooseMatches()
    {
        if (!IsRunning)
            IsMatches = true;
    }

    /// <summary>1 to 10, or for the Model Strategy those its models cover.</summary>
    public IReadOnlyList<int> Durations => IsModelStrategy
        ? [.. ModelsForSymbol.Select(m => m.Description.Duration).Distinct().Order()]
        : [.. Enumerable.Range(1, 10)];

    [ObservableProperty]
    public partial int Duration { get; set; } = 1;

    public IReadOnlyList<int> TimelineLengths => _bar.TimelineLengths;

    /// <summary>The Timeline Length the rules count over; the bar's when the window opens.</summary>
    [ObservableProperty]
    public partial int TimelineLength { get; set; }

    public IReadOnlyList<int> Absences { get; } = [.. Enumerable.Range(5, 6)];

    [ObservableProperty]
    public partial int MinimumAbsence { get; set; } = 5;

    public IReadOnlyList<int> Periods { get; } = [3, JumpVolatility.DefaultPeriod, 10, 20];

    [ObservableProperty]
    public partial int AveragePeriod { get; set; } = JumpVolatility.DefaultPeriod;

    public IReadOnlyList<WaitingUnit> WaitingUnits { get; } = [WaitingUnit.Minutes, WaitingUnit.Hours];

    /// <summary>The Waiting Time after each Contract; 0 judges the rule alone.</summary>
    [ObservableProperty]
    public partial string WaitingTime { get; set; } = "1";

    [ObservableProperty]
    public partial WaitingUnit WaitingUnit { get; set; } = WaitingUnit.Minutes;

    [ObservableProperty]
    public partial string BaseStake { get; set; } = "1.00";

    [ObservableProperty]
    public partial bool WinCompounding { get; set; }

    [ObservableProperty]
    public partial bool LossLimitEnabled { get; set; }

    [ObservableProperty]
    public partial string LossLimit { get; set; } = "10.00";

    [ObservableProperty]
    public partial string MinimumEdge { get; set; } = "1";

    private IEnumerable<IDigitModel> ModelsForSymbol => _models.Where(m => m.Description.SymbolCode == SymbolCode);

    private IReadOnlyList<IDigitModel> FittingModels => [.. ModelsForSymbol.Where(m => m.Description.Duration == Duration)];

    public IReadOnlyList<string> ModelTitles => [.. FittingModels.Select(m => m.Description.Title)];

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

    public string ModelText => ChosenModel?.Description is { } d
        ? $"the gate {d.Gate.Text}" + (d.Trusted ? " · trusted" : " · not trusted")
        : "";

    partial void OnDurationChanged(int value)
    {
        UpdatePayoutText();
        OnModelsChanged();
    }

    private void OnDurationsChanged()
    {
        OnPropertyChanged(nameof(Durations));
        if (Durations is [var first, ..] && !Durations.Contains(Duration))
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

    partial void OnBaseStakeChanged(string value) => Validate();
    partial void OnWaitingTimeChanged(string value) => Validate();
    partial void OnWaitingUnitChanged(WaitingUnit value) => Validate();
    partial void OnLossLimitEnabledChanged(bool value) => Validate();
    partial void OnLossLimitChanged(string value) => Validate();
    partial void OnMinimumEdgeChanged(string value) => Validate();

    /// <summary>Why the settings can't be run; empty when they can.</summary>
    [ObservableProperty]
    public partial string ValidationError { get; private set; } = "";

    // ---- running ------------------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRun), nameof(AreSettingsEditable))]
    public partial bool IsRunning { get; private set; }

    public bool AreSettingsEditable => !IsRunning;

    public bool CanRun => !IsRunning && HasData && ValidationError.Length == 0;

    /// <summary>What the run is doing, or how the last one ended.</summary>
    [ObservableProperty]
    public partial string ProgressText { get; private set; } = "";

    /// <summary>Every run of this window, newest first.</summary>
    public ObservableCollection<BacktestRunViewModel> Runs { get; } = [];

    /// <summary>The run whose days are shown; the newest by default.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedRun))]
    public partial BacktestRunViewModel? SelectedRun { get; private set; }

    public bool HasSelectedRun => SelectedRun is not null;

    /// <summary>Runs the chosen Strategy with these settings.</summary>
    [RelayCommand]
    private Task Run()
    {
        Validate();
        return CanRun ? RunAsync([Chosen()]) : Task.CompletedTask;
    }

    /// <summary>
    /// Runs every Strategy with these settings: Double and Digit Drought with the chosen contract type, Over/Under, Low
    /// Frequency, and every model of the index at this Duration.
    /// </summary>
    [RelayCommand]
    private Task RunAll()
    {
        Validate();
        // A Model Strategy without a model doesn't hold back the others.
        var runnable = ValidationError.Length == 0 || ValidationError == NoModelError();
        if (IsRunning || !HasData || !runnable)
            return Task.CompletedTask;
        List<Candidate> all =
        [
            new(StrategyKind.Double, ChosenType, null),
            new(StrategyKind.DigitDrought, ChosenType, null),
            new(StrategyKind.OverUnder, ContractType.Over, null),
            new(StrategyKind.LowFrequency, ContractType.Differs, null),
            .. FittingModels.Select(m => new Candidate(StrategyKind.Model, ContractType.Differs, m)),
        ];
        return RunAsync(all);
    }

    [RelayCommand]
    private void Cancel() => _run?.Cancel();

    [RelayCommand]
    private void SelectRun(BacktestRunViewModel? run)
    {
        if (SelectedRun is { } old)
            old.IsSelected = false;
        SelectedRun = run;
        if (run is not null)
            run.IsSelected = true;
    }

    [RelayCommand]
    private void ClearRuns()
    {
        if (IsRunning)
            return;
        Runs.Clear();
        SelectRun(null);
        ProgressText = "";
    }

    /// <summary>Where the runs' Contracts are saved as CSV: beside the collected Ticks, outside the repository.</summary>
    public string ResultsFolder => Path.Combine(_collected.Folder, "backtests");

    /// <summary>Saves the selected run's Contracts as a CSV file in <see cref="ResultsFolder"/>.</summary>
    [RelayCommand]
    private void SaveSelectedRun()
    {
        if (SelectedRun is not { Result: { } result } run)
            return;
        try
        {
            Directory.CreateDirectory(ResultsFolder);
            var name = $"backtest-{run.SymbolCode}-{Slug(run.Strategy)}-{_time.GetLocalNow():yyyyMMdd-HHmmss}.csv";
            var path = Path.Combine(ResultsFolder, name);
            File.WriteAllText(path, BacktestCsv.Write(run.SymbolCode, run.Strategy, result), new UTF8Encoding(false));
            ProgressText = $"Saved {result.Count:N0} Contracts to {name}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.SaveFailed(_logger, ex);
            ProgressText = "Saving failed: see the log.";
        }
    }

    [RelayCommand]
    private void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(ResultsFolder);
            _folders.Open(ResultsFolder);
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
        _disposed = true;
        _run?.Cancel();
        // A run still going uses the models: free them once it has stopped.
        _ = _running.ContinueWith(_ =>
        {
            foreach (var model in _models)
                model.Dispose();
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    /// <summary>A Strategy to run: the contract type for Double and Digit Drought, the model for the Model Strategy.</summary>
    private sealed record Candidate(StrategyKind Kind, ContractType Type, IDigitModel? Model);

    private Candidate Chosen() => new(Strategy, ChosenType, IsModelStrategy ? ChosenModel : null);

    private ContractType ChosenType => IsMatches ? ContractType.Matches : ContractType.Differs;

    private async Task RunAsync(IReadOnlyList<Candidate> candidates)
    {
        var symbol = SymbolCode;
        var from = _days[FromDayIndex];
        var to = _days[ToDayIndex];
        var settings = Settings();
        var timelineLength = TimelineLength;
        var absence = MinimumAbsence;
        var period = AveragePeriod;
        var edge = Amount(MinimumEdge) / 100m;
        var low = new LowFrequencySettings(_thresholds[timelineLength], ParseSeed(Seed) ?? 1);
        var span = $"{from:yyyy-MM-dd} – {to:yyyy-MM-dd}";

        using var run = new CancellationTokenSource();
        _run = run;
        IsRunning = true;
        var done = new TaskCompletionSource();
        _running = done.Task;
        try
        {
            ProgressText = "Loading the Ticks…";
            var ticks = await LoadAsync(symbol, from, to, run.Token);
            if (ticks.Start >= ticks.Ticks.Count)
            {
                ProgressText = "Too few Ticks: the Tick Window needs 1000 before the first Contract.";
                return;
            }
            var payouts = _payoutTables.Load(symbol);
            foreach (var candidate in candidates)
            {
                var title = Title(candidate);
                // The Low Frequency Strategy's Trading Blocks replace the Waiting Time.
                var used = candidate.Kind == StrategyKind.LowFrequency ? settings with { WaitingTime = TimeSpan.Zero } : settings;
                var described = Describe(candidate, used, timelineLength, absence, period, edge, low);
                var pick = Pick(candidate, ticks, payouts, timelineLength, absence, period, edge, low);
                var progress = new UiProgress(_ui, share => ProgressText = $"{title}: {share:P0}");
                BacktestRunViewModel row;
                try
                {
                    var result = await Task.Run(
                        () => Backtester.Run(ticks.Ticks, ticks.Start, pick, used, payouts, progress, run.Token), run.Token);
                    row = new BacktestRunViewModel(symbol, title, described, span, result, null);
                    Log.Ran(_logger, title, described, symbol, span, result.Count, result.Wins, result.NetProfit);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    // Only the kind of error: ONNX Runtime's message can name the model's path, and so the user's folder.
                    Log.RunFailed(_logger, title, ex.GetType().Name);
                    row = new BacktestRunViewModel(symbol, title, described, span, null, $"Failed ({ex.GetType().Name}).");
                }
                if (_disposed)
                    return;
                Runs.Insert(0, row);
                SelectRun(row);
            }
            ProgressText = $"Done: {ticks.Ticks.Count - ticks.Start:N0} Ticks of {symbol} replayed.";
        }
        catch (OperationCanceledException)
        {
            ProgressText = "Cancelled.";
        }
        catch (InvalidDataException ex)
        {
            ProgressText = ex.Message;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.LoadFailed(_logger, ex);
            ProgressText = "Reading the collected Ticks failed: see the log.";
        }
        finally
        {
            _run = null;
            IsRunning = false;
            done.TrySetResult();
        }
    }

    /// <summary>The replayed Ticks, and the first the Strategy may buy on.</summary>
    private sealed record LoadedTicks(IReadOnlyList<Tick> Ticks, PipSize PipSize, int Start);

    /// <summary>
    /// The Ticks from <paramref name="from"/> to <paramref name="to"/>, with the day before (when collected) to fill the
    /// Tick Window first. As the bar starts with 1000 Ticks, nothing is bought before 1000 are held.
    /// </summary>
    private async Task<LoadedTicks> LoadAsync(string symbol, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        if (_cache is { } cached && cached.Symbol == symbol && cached.From == from && cached.To == to)
            return cached.Ticks;
        var lead = _days.Contains(from.AddDays(-1)) ? from.AddDays(-1) : from;
        var range = await Task.Run(() => _collected.Load(symbol, lead, to, cancellationToken), cancellationToken);
        var firstOfDay = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var start = 0;
        while (start < range.Ticks.Count && range.Ticks[start].QuoteTime < firstOfDay)
            start++;
        var loaded = new LoadedTicks(range.Ticks, range.PipSize, Math.Max(start, TickWindow.DefaultCapacity - 1));
        _cache = (symbol, from, to, loaded);
        return loaded;
    }

    /// <summary>The Low Frequency Strategy's Frequency Threshold (percent) and the seed of its random moments.</summary>
    private sealed record LowFrequencySettings(decimal Threshold, int Seed);

    private static Func<int, StrategyPick?> Pick(Candidate candidate, LoadedTicks ticks, IReadOnlyDictionary<DigitContract, decimal> payouts,
        int timelineLength, int absence, int period, decimal edge, LowFrequencySettings low) => candidate.Kind switch
        {
            StrategyKind.LowFrequency => StrategyPicks.LowFrequency(ticks.Ticks, timelineLength, low.Threshold,
                new TradingBlocks(new Random(low.Seed), ticks.Ticks[ticks.Start].QuoteTime)),
            StrategyKind.Double => StrategyPicks.Double(ticks.Ticks, candidate.Type, timelineLength, absence),
            StrategyKind.DigitDrought => StrategyPicks.DigitDrought(ticks.Ticks, candidate.Type, timelineLength, period),
            StrategyKind.OverUnder => StrategyPicks.OverUnder(ticks.Ticks, timelineLength),
            _ => StrategyPicks.Model(ticks.Ticks, ticks.PipSize, candidate.Model!, payouts, candidate.Model!.Description.Duration, edge),
        };

    private static string Title(Candidate candidate) => candidate.Kind == StrategyKind.Model
        ? $"Model · {candidate.Model!.Description.Title}"
        : StrategyNames.Of(candidate.Kind);

    private static string Describe(Candidate candidate, BacktestSettings settings, int timelineLength, int absence, int period, decimal edge,
        LowFrequencySettings low)
    {
        var parts = new List<string>();
        if (candidate.Kind is StrategyKind.Double or StrategyKind.DigitDrought or StrategyKind.LowFrequency)
            parts.Add(candidate.Type.ToString());
        parts.Add($"{settings.Duration}t");
        if (candidate.Kind != StrategyKind.Model)
            parts.Add($"timeline {timelineLength}");
        if (candidate.Kind == StrategyKind.Double)
            parts.Add($"absence {absence}");
        if (candidate.Kind == StrategyKind.DigitDrought)
            parts.Add($"period {period}");
        if (candidate.Kind == StrategyKind.Model)
            parts.Add($"edge {edge:P1}");
        if (candidate.Kind == StrategyKind.LowFrequency)
            parts.Add($"≤ {low.Threshold.ToString("0.###", CultureInfo.InvariantCulture)}% · one per 8 h block · seed {low.Seed}");
        else
            parts.Add(settings.WaitingTime == TimeSpan.Zero ? "no wait"
            : settings.WaitingTime.TotalHours >= 1 && settings.WaitingTime.TotalMinutes % 60 == 0 ? $"wait {settings.WaitingTime.TotalHours:0.##} h"
            : $"wait {settings.WaitingTime.TotalMinutes:0.##} min");
        parts.Add($"stake {settings.BaseStake:0.00}" + (settings.WinCompounding ? " compounding" : ""));
        if (settings.LossLimit is { } limit)
            parts.Add($"loss limit {limit:0.00}");
        return string.Join(" · ", parts);
    }

    private BacktestSettings Settings() => new(
        Duration,
        WaitingSpan(Amount(WaitingTime)),
        Amount(BaseStake),
        WinCompounding,
        LossLimitEnabled ? Amount(LossLimit) : null);

    private void Validate()
    {
        var error = "";
        if (!HasData)
            error = "";
        else if (FromDayIndex < 0 || ToDayIndex < 0 || FromDayIndex > ToDayIndex)
            error = "Choose a From day on or before the To day.";
        else if (!TryParseAmount(BaseStake, out var stake) || stake <= 0)
            error = "Enter a Base Stake above 0.";
        else if (Math.Floor(stake * 100m) / 100m != stake)
            error = "The Base Stake can have at most two decimals.";
        else if (IsWaitingTimeUsed && (!TryParseAmount(WaitingTime, out var waiting) || WaitingSpan(waiting) > MaxWaitingTime))
            error = "The Waiting Time must be from 0 to 24 hours.";
        else if (IsLowFrequencyStrategy && !FrequencyThresholdTable.TryParse(FrequencyThreshold, out _))
            error = "The Frequency Threshold must be above 0% and below 100%.";
        else if (IsLowFrequencyStrategy && ParseSeed(Seed) is null)
            error = "The Seed must be a whole number from 0.";
        else if (LossLimitEnabled && (!TryParseAmount(LossLimit, out var limit) || limit <= 0))
            error = "Enter a Loss Limit above 0, or switch it off.";
        else if (IsModelStrategy && (!TryParseAmount(MinimumEdge, out var edge) || edge > MaxMinimumEdge))
            error = "The Minimum Edge must be from 0% to 50%.";
        else if (IsModelStrategy && ChosenModel is null)
            error = NoModelError();
        ValidationError = error;
        OnPropertyChanged(nameof(CanRun));
    }

    private string NoModelError() => $"No model fits {SymbolCode} at Duration {Duration}: run the digit study (digitstudy report).";

    private TimeSpan WaitingSpan(decimal value)
    {
        var minutes = (double)value * (WaitingUnit == WaitingUnit.Hours ? 60 : 1);
        return minutes > MaxWaitingTime.TotalMinutes * 2 ? MaxWaitingTime * 2 : TimeSpan.FromMinutes(minutes);
    }

    private static int? ParseSeed(string text) =>
        int.TryParse(text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var seed) ? seed : null;

    private static decimal Amount(string text) => TryParseAmount(text, out var value) ? value : 0m;

    /// <summary>Accepts a dot or a comma as decimal separator, whatever the system's culture.</summary>
    private static bool TryParseAmount(string text, out decimal value) =>
        decimal.TryParse(text?.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);

    private static string Slug(string text) =>
        new([.. text.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')]);

    /// <summary>Starts from the Strategy window's remembered settings; the backtest remembers none of its own.</summary>
    private void RestoreStrategySettings(ISettingsStore settings)
    {
        if (Enum.TryParse<StrategyKind>(settings.GetString(SettingKeys.StrategyKind), out var strategy))
            Strategy = strategy;
        IsMatches = settings.GetString(SettingKeys.StrategyType) == nameof(ContractType.Matches);
        BaseStake = settings.GetString(SettingKeys.StrategyBaseStake) ?? BaseStake;
        WinCompounding = settings.GetString(SettingKeys.StrategyWinCompounding) == "true";
        if (int.TryParse(settings.GetString(SettingKeys.StrategyDuration), CultureInfo.InvariantCulture, out var duration) && duration is >= 1 and <= 10)
            Duration = duration;
        if (int.TryParse(settings.GetString(SettingKeys.StrategyMinimumAbsence), CultureInfo.InvariantCulture, out var absence) && Absences.Contains(absence))
            MinimumAbsence = absence;
        if (int.TryParse(settings.GetString(SettingKeys.StrategyAveragePeriod), CultureInfo.InvariantCulture, out var period) && Periods.Contains(period))
            AveragePeriod = period;
        WaitingTime = settings.GetString(SettingKeys.StrategyWaitingTime) ?? WaitingTime;
        if (Enum.TryParse<WaitingUnit>(settings.GetString(SettingKeys.StrategyWaitingUnit), out var unit))
            WaitingUnit = unit;
        LossLimitEnabled = settings.GetString(SettingKeys.StrategyLossLimitEnabled) == "true";
        LossLimit = settings.GetString(SettingKeys.StrategyLossLimit) ?? LossLimit;
        MinimumEdge = settings.GetString(SettingKeys.StrategyMinimumEdge) ?? MinimumEdge;
        _modelKind = settings.GetString(SettingKeys.StrategyModel) ?? "";
        _thresholds.Restore(settings);
        if (Strategy == StrategyKind.LowFrequency
            && int.TryParse(settings.GetString(SettingKeys.StrategyLowFrequencyTimelineLength), CultureInfo.InvariantCulture, out var length)
            && TimelineLengths.Contains(length))
            TimelineLength = length;
        FrequencyThreshold = _thresholds.Text(TimelineLength);
    }

    /// <summary>Reports progress on the UI thread, at most once per whole percent.</summary>
    private sealed class UiProgress(IUiDispatcher ui, Action<double> report) : IProgress<double>
    {
        private int _last = -1;

        public void Report(double value)
        {
            var percent = (int)(value * 100);
            if (Interlocked.Exchange(ref _last, percent) != percent)
                ui.Post(() => report(value));
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "Backtest {Strategy} ({Settings}) on {Symbol}, {Period}: {Contracts} Contracts, {Wins} won, net {Net}")]
        public static partial void Ran(ILogger logger, string strategy, string settings, string symbol, string period, int contracts,
            int wins, decimal net);

        [LoggerMessage(Level = LogLevel.Error, Message = "Backtest {Strategy} failed ({Error})")]
        public static partial void RunFailed(ILogger logger, string strategy, string error);

        [LoggerMessage(Level = LogLevel.Error, Message = "Reading the collected Ticks failed")]
        public static partial void LoadFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "Saving a backtest's Contracts failed")]
        public static partial void SaveFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Opening the backtests folder failed")]
        public static partial void OpenFolderFailed(ILogger logger, Exception exception);
    }
}

/// <summary>One finished backtest, as a row of the Backtest window.</summary>
public sealed partial class BacktestRunViewModel : ObservableObject
{
    public BacktestRunViewModel(string symbolCode, string strategy, string settings, string period, BacktestResult? result, string? error)
    {
        SymbolCode = symbolCode;
        Strategy = strategy;
        Settings = settings;
        Period = period;
        Result = result;
        Error = error;
        Days = result is null ? [] : [.. result.Days.Select(d => new BacktestDayRow(d))];
    }

    public string SymbolCode { get; }

    /// <summary>"Double", "Over/Under", "Model · Frequency counts"…</summary>
    public string Strategy { get; }

    /// <summary>The settings it ran with, in a line.</summary>
    public string Settings { get; }

    /// <summary>"2026-11-22 – 2026-12-22".</summary>
    public string Period { get; }

    /// <summary>Null when the run failed.</summary>
    public BacktestResult? Result { get; }

    public string? Error { get; }

    public IReadOnlyList<BacktestDayRow> Days { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public string ContractsText => Result is { } r ? r.Count.ToString("N0", CultureInfo.InvariantCulture) : "—";

    public string WinsText => Result is { } r ? r.Wins.ToString("N0", CultureInfo.InvariantCulture) : "—";

    public string WinRateText => Result?.WinRate is { } rate ? Percent(rate) : "—";

    /// <summary>The average Break-even Rate of the priced Contracts, or "no price".</summary>
    public string BreakEvenText => Result?.BreakEvenRate is { } rate ? Percent(rate) : Result is { Count: > 0 } ? "no price" : "—";

    /// <summary>The win rate of the priced Contracts above (+) or below (−) their Break-even Rate, in percentage points.</summary>
    public string EdgeText
    {
        get
        {
            if (Result is not { BreakEvenRate: { } breakEven } r)
                return "—";
            var priced = r.Contracts.Where(c => c.Payout is not null).ToList();
            var edge = (double)priced.Count(c => c.Won) / priced.Count - breakEven;
            return (edge >= 0 ? "+" : "−") + Math.Abs(edge * 100).ToString("0.00", CultureInfo.InvariantCulture) + " pp";
        }
    }

    public string PValueText => Result?.PValue is { } p
        ? p < 0.0001 ? "<0.0001" : p.ToString("0.####", CultureInfo.InvariantCulture)
        : "—";

    public string NetText => Result is { } r && r.Unpriced < r.Count ? Signed(r.NetProfit) : "—";

    public string MaxDrawdownText => Result is { } r && r.Unpriced < r.Count ? r.MaxDrawdown.ToString("0.00", CultureInfo.InvariantCulture) : "—";

    /// <summary>The net profit is above 0.</summary>
    public bool IsProfitable => Result is { } r && r.Unpriced < r.Count && r.NetProfit > 0;

    /// <summary>The net profit is below 0.</summary>
    public bool IsLosing => Result is { } r && r.Unpriced < r.Count && r.NetProfit < 0;

    /// <summary>Beats the Break-even Rate with p &lt; 0.01, as the digit study's gate asks of each test period.</summary>
    public bool IsSignificant => Result?.PValue < 0.01;

    /// <summary>What else to know: unpriced and left-out Contracts, an early stop, a failure.</summary>
    public string Notes
    {
        get
        {
            if (Error is not null)
                return Error;
            var r = Result!;
            var notes = new List<string>();
            if (r.Count == 0)
                notes.Add("no Contract bought");
            if (r.Unpriced > 0)
                notes.Add($"{r.Unpriced:N0} without a price");
            if (r.LeftOut > 0)
                notes.Add($"{r.LeftOut:N0} left out for gaps");
            if (IsSignificant)
                notes.Add("beats the Break-even Rate, p < 0.01");
            if (r.StopReason is { } stop)
                notes.Add(stop);
            return string.Join(" · ", notes);
        }
    }

    internal static string Percent(double share) => (share * 100).ToString("0.00", CultureInfo.InvariantCulture) + "%";

    internal static string Signed(decimal value) =>
        (value >= 0 ? "+" : "−") + Math.Abs(value).ToString("0.00", CultureInfo.InvariantCulture);
}

/// <summary>One UTC day of a backtest.</summary>
public sealed class BacktestDayRow(BacktestDay day)
{
    public string DayText { get; } = day.Day.ToString("yyyy-MM-dd ddd", CultureInfo.InvariantCulture);

    public string ContractsText { get; } = day.Contracts.ToString("N0", CultureInfo.InvariantCulture);

    public string WinRateText { get; } = day.Contracts == 0 ? "—" : BacktestRunViewModel.Percent((double)day.Wins / day.Contracts);

    public string NetText { get; } = BacktestRunViewModel.Signed(day.NetProfit);

    public bool IsProfitable { get; } = day.NetProfit > 0;

    public bool IsLosing { get; } = day.NetProfit < 0;
}

/// <summary>A backtest's Contracts as CSV: invariant format, ISO 8601 UTC times.</summary>
public static class BacktestCsv
{
    public const string Header = "bought_at,symbol,strategy,contract_type,digit,duration,settled_digit,result,stake,payout_per_stake,profit";

    public static string Write(string symbolCode, string strategy, BacktestResult result)
    {
        var text = new StringBuilder().AppendLine(Header);
        foreach (var c in result.Contracts)
        {
            text.AppendLine(string.Join(",",
                c.BoughtAt.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                CsvText.Field(symbolCode),
                CsvText.Field(strategy),
                c.Contract.Type.ToString(),
                c.Contract.Digit.ToString(CultureInfo.InvariantCulture),
                c.Contract.Duration.ToString(CultureInfo.InvariantCulture),
                c.SettledDigit.ToString(CultureInfo.InvariantCulture),
                c.Won ? "Won" : "Lost",
                CsvText.Money(c.Stake),
                c.Payout is { } payout ? payout.ToString(CultureInfo.InvariantCulture) : "",
                c.Profit is { } profit ? CsvText.Money(profit) : ""));
        }
        return text.ToString();
    }
}
