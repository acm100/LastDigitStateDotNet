using LastDigit.Core;
using LastDigit.Presentation;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LastDigit.Tests.Presentation;

/// <summary>The Backtest window, driven as the user would: pick the days and a Strategy, run, read the rows.</summary>
public sealed class BacktestViewModelTests : IDisposable
{
    private static readonly Symbol R100 = new("R_100", "Volatility 100 Index", new PipSize(2));
    private static readonly DateOnly Day1 = new(2026, 12, 1);
    private static readonly DateOnly Day2 = new(2026, 12, 2);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "lastdigit-backtest-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeTickFeed _feed = new();
    private readonly MemorySettings _settings = new();
    private readonly FakeModelSource _models = new();
    private readonly MemoryPayoutTable _payouts = new();
    private readonly MemoryCollectedTicks _collected;
    private readonly BarViewModel _bar;
    private BacktestViewModel? _vm;

    public BacktestViewModelTests()
    {
        _collected = new MemoryCollectedTicks(_folder);
        _collected.Add(Day1, 1500, seed: 1);
        _collected.Add(Day2, 1500, seed: 2);
        _bar = new BarViewModel(_feed, new ImmediateDispatcher(), _settings, _time, NullLogger<BarViewModel>.Instance, new FakeAppWindows());
        _payouts.Payouts[new DigitContract(ContractType.Differs, 0, 1)] = 1.09m;
        foreach (var digit in Enumerable.Range(0, 10))
            _payouts.Payouts[new DigitContract(ContractType.Differs, digit, 1)] = 1.09m;
    }

    private BacktestViewModel Vm => _vm ??= new BacktestViewModel(_bar, _collected, _payouts, _models, _settings, new FakeFolderOpener(),
        new ImmediateDispatcher(), _time, NullLogger<BacktestViewModel>.Instance);

    public void Dispose()
    {
        _vm?.Dispose();
        _bar.Dispose();
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void It_opens_on_the_bars_index_with_every_collected_day_and_the_Strategy_windows_settings()
    {
        _settings.SetString(SettingKeys.StrategyKind, nameof(StrategyKind.DigitDrought));
        _settings.SetString(SettingKeys.StrategyType, nameof(ContractType.Matches));
        _settings.SetString(SettingKeys.StrategyDuration, "3");
        _settings.SetString(SettingKeys.StrategyAveragePeriod, "20");
        _settings.SetString(SettingKeys.StrategyBaseStake, "2.50");
        _settings.SetString(SettingKeys.StrategyWaitingTime, "5");

        Assert.Equal(["R_100"], Vm.SymbolCodes);
        Assert.Equal(0, Vm.SymbolIndex);
        Assert.Equal(["2026-12-01", "2026-12-02"], Vm.DayTexts);
        Assert.Equal((0, 1), (Vm.FromDayIndex, Vm.ToDayIndex));
        Assert.Equal(StrategyKind.DigitDrought, Vm.Strategy);
        Assert.True(Vm.IsMatches);
        Assert.Equal(3, Vm.Duration);
        Assert.Equal(20, Vm.AveragePeriod);
        Assert.Equal("2.50", Vm.BaseStake);
        Assert.Equal("5", Vm.WaitingTime);
        Assert.Equal(_bar.SelectedTimelineLength, Vm.TimelineLength);
        Assert.True(Vm.CanRun);
        Assert.Equal(6, _settings.Values.Count);   // nothing of its own is remembered
    }

    [Fact]
    public async Task A_run_shows_what_the_Backtester_gives_on_those_Ticks()
    {
        Vm.Strategy = StrategyKind.DigitDrought;
        Vm.WaitingTime = "0";

        await Vm.RunCommand.ExecuteAsync(null);

        var row = Assert.Single(Vm.Runs);
        var ticks = _collected.All;
        var expected = Backtester.Run(ticks, 999, StrategyPicks.DigitDrought(ticks, ContractType.Differs, 1000, 5),
            new BacktestSettings(1, TimeSpan.Zero, 1m, false, null), _payouts.Payouts);
        Assert.Equal(expected.Count, row.Result!.Count);
        Assert.Equal(expected.NetProfit, row.Result.NetProfit);
        Assert.True(expected.Count > 100);
        Assert.Equal("Digit Drought", row.Strategy);
        Assert.Equal("Differs · 1t · timeline 1000 · period 5 · no wait · stake 1.00", row.Settings);
        Assert.Equal("2026-12-01 – 2026-12-02", row.Period);
        Assert.Same(row, Vm.SelectedRun);
        Assert.True(row.IsSelected);
        Assert.False(Vm.IsRunning);
        Assert.StartsWith("Done", Vm.ProgressText);
    }

    [Fact]
    public async Task The_day_before_the_From_day_only_fills_the_Tick_Window()
    {
        Vm.Strategy = StrategyKind.DigitDrought;
        Vm.WaitingTime = "0";
        Vm.FromDayIndex = 1;

        await Vm.RunCommand.ExecuteAsync(null);

        var contracts = Vm.Runs[0].Result!.Contracts;
        Assert.NotEmpty(contracts);
        Assert.All(contracts, c => Assert.True(DateOnly.FromDateTime(c.BoughtAt.UtcDateTime) == Day2));
        Assert.Equal("2026-12-02 – 2026-12-02", Vm.Runs[0].Period);
    }

    [Fact]
    public async Task Run_all_replays_every_Strategy_and_every_model_at_the_Duration()
    {
        _models.Models.Add(FakeDigitModel.For("R_100", 1, Even(), "frequency"));
        _models.Models.Add(FakeDigitModel.For("R_100", 1, Even(), "gru"));
        _models.Models.Add(FakeDigitModel.For("R_100", 2, Even(), "logistic"));
        _models.Models.Add(FakeDigitModel.For("R_50", 1, Even(), "logistic"));

        await Vm.RunAllCommand.ExecuteAsync(null);

        Assert.Equal(["Model · gru model", "Model · frequency model", "Low Frequency", "Over/Under", "Digit Drought", "Double"],
            Vm.Runs.Select(r => r.Strategy));
        Assert.Same(Vm.Runs[0], Vm.SelectedRun);
        Assert.Equal(0, Vm.Runs[0].Result!.Count);   // even odds never clear the Minimum Edge
        Assert.Contains("no Contract bought", Vm.Runs[0].Notes);
        Assert.Equal(Vm.Runs[3].Result!.Count, Vm.Runs[3].Result!.Unpriced);   // Over/Under has no price
        Assert.Equal("—", Vm.Runs[3].NetText);
    }

    [Fact]
    public async Task A_model_with_an_edge_buys_its_best_Contract()
    {
        // Digit 0 is said to come up 1% of the time: Differs 0 wins 99% at 1.09, an expected profit of 7.9%.
        var model = FakeDigitModel.For("R_100", 1, [0.01, .11, .11, .11, .11, .11, .11, .11, .11, .11]);
        _models.Models.Add(model);
        Vm.Strategy = StrategyKind.Model;
        Vm.WaitingTime = "0";

        await Vm.RunCommand.ExecuteAsync(null);

        var result = Vm.Runs[0].Result!;
        Assert.True(result.Count > 100);
        Assert.All(result.Contracts, c => Assert.Equal(new DigitContract(ContractType.Differs, 0, 1), c.Contract));
        Assert.Equal(ModelFeatures.Size, model.Seen[0].Count);
    }

    [Fact]
    public async Task A_model_that_fails_gives_a_row_that_says_so()
    {
        _models.Models.Add(new FakeDigitModel(FakeDigitModel.For("R_100", 1, Even()).Description,
            _ => throw new InvalidOperationException("C:\\Users\\someone\\model.onnx is broken")));
        Vm.Strategy = StrategyKind.Model;

        await Vm.RunCommand.ExecuteAsync(null);

        var row = Assert.Single(Vm.Runs);
        Assert.Null(row.Result);
        Assert.Equal("Failed (InvalidOperationException).", row.Notes);   // never the message: it can name the user's folder
    }

    [Fact]
    public async Task Without_a_fitting_model_the_Model_Strategy_cant_run_but_the_others_can()
    {
        Vm.Strategy = StrategyKind.Model;

        Assert.StartsWith("No model fits R_100", Vm.ValidationError);
        Assert.False(Vm.CanRun);
        await Vm.RunCommand.ExecuteAsync(null);
        Assert.Empty(Vm.Runs);

        await Vm.RunAllCommand.ExecuteAsync(null);
        Assert.Equal(["Low Frequency", "Over/Under", "Digit Drought", "Double"], Vm.Runs.Select(r => r.Strategy));
    }

    [Fact]
    public async Task The_Low_Frequency_Strategy_replays_its_blocks_and_seeded_moments_without_a_Waiting_Time()
    {
        Vm.Strategy = StrategyKind.LowFrequency;
        Vm.WaitingTime = "5";   // not used: the Trading Blocks space its Contracts
        Vm.Seed = "7";

        await Vm.RunCommand.ExecuteAsync(null);

        var row = Assert.Single(Vm.Runs);
        var ticks = _collected.All;
        var expected = Backtester.Run(ticks, 999,
            StrategyPicks.LowFrequency(ticks, 1000, 7.5m, new TradingBlocks(new Random(7), ticks[999].QuoteTime)),
            new BacktestSettings(1, TimeSpan.Zero, 1m, false, null), _payouts.Payouts);
        Assert.Equal(expected.Contracts.Select(c => (c.BoughtAt, c.Contract)), row.Result!.Contracts.Select(c => (c.BoughtAt, c.Contract)));
        Assert.Equal("Differs · 1t · timeline 1000 · ≤ 7.5% · one per 8 h block · seed 7 · stake 1.00", row.Settings);
    }

    [Fact]
    public void The_threshold_follows_the_Timeline_Length_and_the_Seed_must_be_a_whole_number()
    {
        Vm.Strategy = StrategyKind.LowFrequency;

        Vm.TimelineLength = 250;
        Assert.Equal("6.5", Vm.FrequencyThreshold);
        Vm.Seed = "1.5";
        Assert.Equal("The Seed must be a whole number from 0.", Vm.ValidationError);
        Vm.Seed = "42";
        Vm.FrequencyThreshold = "abc";
        Assert.Equal("The Frequency Threshold must be above 0% and below 100%.", Vm.ValidationError);
        Vm.FrequencyThreshold = "6";
        Assert.True(Vm.CanRun, Vm.ValidationError);
    }

    [Theory]
    [InlineData("0", "1", "Enter a Base Stake above 0.")]
    [InlineData("1.005", "1", "The Base Stake can have at most two decimals.")]
    [InlineData("1", "25", "The Waiting Time must be from 0 to 24 hours.")]
    public void Invalid_settings_are_refused(string stake, string waitingHours, string error)
    {
        Vm.BaseStake = stake;
        Vm.WaitingUnit = WaitingUnit.Hours;
        Vm.WaitingTime = waitingHours;

        Assert.Equal(error, Vm.ValidationError);
        Assert.False(Vm.CanRun);
    }

    [Fact]
    public void A_From_day_after_the_To_day_is_refused()
    {
        Vm.FromDayIndex = 1;
        Vm.ToDayIndex = 0;

        Assert.Equal("Choose a From day on or before the To day.", Vm.ValidationError);
    }

    [Fact]
    public void Without_collected_Ticks_it_says_how_to_collect_them()
    {
        var empty = new BacktestViewModel(_bar, new MemoryCollectedTicks(_folder), _payouts, _models, _settings, new FakeFolderOpener(),
            new ImmediateDispatcher(), _time, NullLogger<BacktestViewModel>.Instance);

        Assert.True(empty.HasNoData);
        Assert.False(empty.CanRun);
        Assert.Contains("digitstudy collect", empty.NoDataText);
        empty.Dispose();
    }

    [Fact]
    public async Task The_selected_runs_Contracts_are_saved_as_CSV()
    {
        Vm.Strategy = StrategyKind.Double;

        await Vm.RunCommand.ExecuteAsync(null);
        Vm.SaveSelectedRunCommand.Execute(null);

        var file = Assert.Single(Directory.GetFiles(Vm.ResultsFolder));
        Assert.Equal("backtest-R_100-double-20261223-120000.csv", Path.GetFileName(file));
        var lines = File.ReadAllLines(file);
        Assert.Equal(BacktestCsv.Header, lines[0]);
        Assert.Equal(Vm.Runs[0].Result!.Count + 1, lines.Length);
    }

    [Fact]
    public void Closing_the_window_frees_the_models()
    {
        var model = FakeDigitModel.For("R_100", 1, Even());
        _models.Models.Add(model);
        _ = Vm;

        Vm.Dispose();

        Assert.True(SpinWait.SpinUntil(() => model.IsDisposed, TimeSpan.FromSeconds(5)));
    }

    private static double[] Even() => [.. Enumerable.Repeat(0.1, 10)];

    /// <summary>Collected days the test fills: one Tick every 2 s from midnight UTC, with random Last Digits.</summary>
    private sealed class MemoryCollectedTicks(string folder) : ICollectedTicks
    {
        private readonly SortedDictionary<DateOnly, List<Tick>> _days = [];

        public string Folder { get; } = folder;

        public List<Tick> All => [.. _days.Values.SelectMany(d => d)];

        public void Add(DateOnly day, int count, int seed)
        {
            var random = new Random(seed);
            var midnight = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            _days[day] = [.. Enumerable.Range(0, count).Select(i => Tick.Create(R100, midnight.AddSeconds(2 * i), 1000m + random.Next(10) / 100m))];
        }

        public IReadOnlyList<string> Symbols() => _days.Count > 0 ? ["R_100"] : [];

        public IReadOnlyList<DateOnly> Days(string symbolCode) => symbolCode == "R_100" ? [.. _days.Keys] : [];

        public CollectedRange Load(string symbolCode, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
            new([.. _days.Where(d => d.Key >= from && d.Key <= to).SelectMany(d => d.Value)], R100.PipSize);
    }
}
