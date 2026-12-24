using LastDigit.Core;
using LastDigit.Presentation;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LastDigit.Tests.Presentation;

/// <summary>
/// The Strategy, driven from outside: live Ticks through the bar's feed, Trade Mode on a scripted connection, a fake
/// clock kept live by filler ticks (as the real feed is). The Timeline Length is the default 1000 Ticks.
/// </summary>
public sealed class StrategyViewModelTests : IAsyncDisposable
{
    private static readonly Symbol R100 = new("R_100", "Volatility 100 Index", new PipSize(2));
    private static readonly Symbol R50 = new("R_50", "Volatility 50 Index", new PipSize(4));
    private static readonly Account Demo = new("DOT1", AccountKind.Demo, "USD", 10000m);
    private static readonly Account Real = new("CR1", AccountKind.Real, "USD", 100m);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeTickFeed _feed = new() { Symbols = () => [R100, R50] };
    private readonly ScriptedGateway _gateway = new();
    private readonly MemorySettings _settings = new();
    private readonly MemoryRecorder _recorder = new();
    private readonly FakeModelSource _models = new();
    private readonly MemoryPayoutTable _payouts = new();
    private readonly RecordingLogger<StrategyViewModel> _log = new();
    private readonly BarViewModel _bar;
    private readonly TradeModeViewModel _trade;
    private StrategyViewModel? _vm;
    private int _second;
    private Random _random = new FixedRandom(0);   // the Low Frequency Strategy's moments: at the start of each block

    public StrategyViewModelTests()
    {
        var ui = new ImmediateDispatcher();
        var windows = new FakeAppWindows();
        _bar = new BarViewModel(_feed, ui, _settings, _time, NullLogger<BarViewModel>.Instance, windows);
        _trade = new TradeModeViewModel(_gateway, ui, _time, windows, NullLogger<TradeModeViewModel>.Instance);
    }

    private StrategyViewModel Vm => _vm ??= NewWindow();

    private StrategyViewModel NewWindow() => new(_bar, _trade, _recorder, _settings, new FakeFolderOpener(), new ImmediateDispatcher(),
        _time, _log, _models, _payouts, _random);

    private ScriptedConnection Deriv => _gateway.Latest!;

    public async ValueTask DisposeAsync()
    {
        _vm?.Dispose();
        await _trade.DisposeAsync();
        _bar.Dispose();
    }

    /// <summary>
    /// 180 Ticks of every digit but 7, a Double of 7, then 9 more without 7: the Least Frequent Digit is 7 (twice), it
    /// has a Double, and it has been absent for 9 Ticks. Filler ticks and a few more 7s keep it that way.
    /// </summary>
    private static int[] SevenIsRareWithDouble() =>
        [.. Enumerable.Repeat(Fillers, 20).SelectMany(d => d), 7, 7, .. Fillers];

    private static readonly int[] Fillers = [0, 1, 2, 3, 4, 5, 6, 8, 9];
    private int _filler;

    /// <summary>Feed live with <paramref name="history"/>, Trade Mode on the Demo Account (or <paramref name="account"/>).</summary>
    private async Task Ready(int[] history, Account? account = null)
    {
        await _bar.StartAsync(CancellationToken.None);
        _feed.SetState(ConnectionState.Streaming);
        _feed.LoadHistory(R100, _time.GetUtcNow(), [.. history.Select(d => NextTick(d))]);
        await _trade.StartAsync(new Login("123", "token", LoginMethod.PersonalToken, null), account ?? Demo, CancellationToken.None);
    }

    private async Task Running(int[]? history = null, Action<StrategyViewModel>? setUp = null)
    {
        await Ready(history ?? SevenIsRareWithDouble());
        Vm.BaseStake = "1.00";
        setUp?.Invoke(Vm);
        Assert.True(Vm.CanStart, Vm.ValidationError);
        Vm.StartCommand.Execute(null);
        Assert.True(Vm.IsRunning);
    }

    private Tick NextTick(int digit) =>
        Tick.Create(R100, DateTimeOffset.FromUnixTimeSeconds(1_766_400_000 + _second++), 1000m + digit / 100m);

    private void LiveTick(int digit) => _feed.SendTick(NextTick(digit), _time.GetUtcNow());

    /// <summary>Lets <paramref name="span"/> pass with a filler tick every 4 s, so the feed stays live (it is stale after 5 s).</summary>
    private void Pass(TimeSpan span)
    {
        while (span > TimeSpan.Zero)
        {
            var step = span < TimeSpan.FromSeconds(4) ? span : TimeSpan.FromSeconds(4);
            _time.Advance(step);
            span -= step;
            LiveTick(Fillers[_filler++ % Fillers.Length]);
        }
    }

    // ---- trigger --------------------------------------------------------------------------------

    [Fact]
    public async Task The_first_live_tick_ending_in_the_Least_Frequent_Digit_buys_a_Differs_Contract_on_it()
    {
        await Running();

        LiveTick(3);
        Assert.Empty(Deriv.Orders);

        LiveTick(7);
        Assert.Equal(new ContractOrder("R_100", ContractType.Differs, 7, 1, 1.00m), Assert.Single(Deriv.Orders));
    }

    [Fact]
    public async Task Without_a_Double_of_the_Least_Frequent_Digit_nothing_is_bought()
    {
        int[] sevenTwiceApart = [.. Enumerable.Repeat(Fillers, 20).SelectMany(d => d), 7, 0, 7, .. Fillers];
        await Running(sevenTwiceApart);

        LiveTick(7);

        Assert.Empty(Deriv.Orders);
    }

    [Fact]
    public async Task On_a_tie_the_smaller_digit_is_the_Least_Frequent_Digit()
    {
        int[] others = [0, 1, 2, 3, 5, 6, 8, 9];
        int[] fourAndSevenDoubled = [.. Enumerable.Repeat(others, 5).SelectMany(d => d), 7, 7, 4, 4, .. others];
        await Running(fourAndSevenDoubled);

        LiveTick(7);
        Assert.Empty(Deriv.Orders);   // 4 and 7 tie at two each: the smaller, 4, is the Least Frequent Digit

        LiveTick(4);
        Assert.Equal(4, Assert.Single(Deriv.Orders).Digit);
    }

    [Fact]
    public async Task The_toggle_buys_Matches_instead_with_the_chosen_Duration()
    {
        await Running(setUp: vm =>
        {
            vm.IsMatches = true;
            vm.Duration = 5;
        });

        LiveTick(7);

        var order = Assert.Single(Deriv.Orders);
        Assert.Equal(ContractType.Matches, order.Type);
        Assert.Equal(5, order.Duration);
    }

    [Fact]
    public async Task Only_one_Contract_is_open_at_a_time()
    {
        await Running();

        LiveTick(7);
        LiveTick(7);

        Assert.Single(Deriv.Orders);
    }

    [Fact]
    public async Task The_next_Contract_waits_the_Waiting_Time_from_when_the_last_one_settled()
    {
        await Running(setUp: vm =>
        {
            vm.WaitingTime = "2";
            vm.WaitingUnit = WaitingUnit.Minutes;
        });
        LiveTick(7);
        Pass(TimeSpan.FromSeconds(30));
        Deriv.Win(0.09m, _time.GetUtcNow());

        Pass(TimeSpan.FromSeconds(119));
        LiveTick(7);
        Assert.Single(Deriv.Orders);

        Pass(TimeSpan.FromSeconds(1));
        foreach (var filler in Fillers.Take(5))
            LiveTick(filler);   // the 7 just seen must be absent for the Minimum Absence again
        LiveTick(7);
        Assert.Equal(2, Deriv.Orders.Count);
    }

    [Theory]
    [InlineData(5, 4, false)]
    [InlineData(5, 5, true)]
    [InlineData(10, 9, false)]
    [InlineData(10, 10, true)]
    public async Task The_digit_must_have_been_absent_for_the_Minimum_Absence(int minimumAbsence, int ticksSince, bool buys)
    {
        int[] history = [.. Enumerable.Repeat(Fillers, 20).SelectMany(d => d), 7, 7, .. Enumerable.Range(0, ticksSince).Select(i => Fillers[i % Fillers.Length])];
        await Running(history, vm => vm.MinimumAbsence = minimumAbsence);

        LiveTick(7);

        Assert.Equal(buys ? 1 : 0, Deriv.Orders.Count);
    }

    [Fact]
    public async Task The_triggering_tick_is_not_counted_in_the_frequencies_it_is_tested_against()
    {
        // Before the trigger, 3 has 20 (with a Double) and 1 has 21: 3 is least frequent. The trigger tick would make
        // it 21, tying with 1 (which would win the tie), but it is judged on the Ticks before it.
        int[] withoutOneAndThree = [0, 2, 4, 5, 6, 7, 8, 9];
        int[] history =
        [
            .. Enumerable.Repeat(withoutOneAndThree, 21).SelectMany(d => d), .. Enumerable.Repeat(1, 21),
            .. Enumerable.Repeat(new[] { 3, 0 }, 18).SelectMany(d => d), 3, 3, .. withoutOneAndThree,
        ];
        await Running(history);

        LiveTick(3);

        Assert.Equal(3, Assert.Single(Deriv.Orders).Digit);
    }

    // ---- stake ----------------------------------------------------------------------------------

    [Fact]
    public async Task Win_Compounding_adds_the_won_profit_in_whole_cents_and_a_loss_goes_back_to_the_Base_Stake()
    {
        await Running(setUp: vm =>
        {
            vm.WinCompounding = true;
            vm.WaitingTime = "1";
        });

        LiveTick(7);
        Deriv.Win(0.087m, _time.GetUtcNow());
        Pass(TimeSpan.FromMinutes(1));
        LiveTick(7);
        Assert.Equal(1.08m, Deriv.Orders[^1].Stake);   // 1.087 rounded down to cents

        Deriv.Win(0.09m, _time.GetUtcNow());
        Pass(TimeSpan.FromMinutes(1));
        LiveTick(7);
        Assert.Equal(1.17m, Deriv.Orders[^1].Stake);

        Deriv.Lose(_time.GetUtcNow());
        Pass(TimeSpan.FromMinutes(1));
        LiveTick(7);
        Assert.Equal(1.00m, Deriv.Orders[^1].Stake);
    }

    [Fact]
    public async Task Without_Win_Compounding_every_Contract_uses_the_Base_Stake()
    {
        await Running(setUp: vm => vm.WaitingTime = "1");

        LiveTick(7);
        Deriv.Win(0.087m, _time.GetUtcNow());
        Pass(TimeSpan.FromMinutes(1));
        LiveTick(7);

        Assert.Equal(1.00m, Deriv.Orders[^1].Stake);
    }

    // ---- rejections and the Loss Limit ------------------------------------------------------

    [Fact]
    public async Task A_rejected_buy_is_recorded_keeps_the_Strategy_running_and_restarts_the_Waiting_Time()
    {
        await Running(setUp: vm => vm.WaitingTime = "1");
        LiveTick(7);

        Deriv.Reject("Minimum stake is 0.35.", _time.GetUtcNow());

        Assert.True(Vm.IsRunning);
        var record = Assert.Single(_recorder.Records);
        Assert.Equal(ContractResult.Rejected, record.Result);
        Assert.Equal("Minimum stake is 0.35.", record.Reason);
        LiveTick(7);
        Assert.Single(Deriv.Orders);
        Pass(TimeSpan.FromMinutes(1));
        LiveTick(7);
        Assert.Equal(2, Deriv.Orders.Count);
    }

    [Fact]
    public async Task The_Loss_Limit_stops_the_Strategy_Run_on_its_net_result()
    {
        await Running(setUp: vm =>
        {
            vm.WaitingTime = "1";
            vm.LossLimitEnabled = true;
            vm.LossLimit = "1.50";
        });

        LiveTick(7);
        Deriv.Lose(_time.GetUtcNow());           // −1.00
        Assert.True(Vm.IsRunning);
        Pass(TimeSpan.FromMinutes(1));
        LiveTick(7);
        Deriv.Lose(_time.GetUtcNow());           // −2.00

        Assert.False(Vm.IsRunning);
        Assert.Contains("Loss Limit", Vm.StopReason);
    }

    [Fact]
    public async Task With_the_Loss_Limit_off_losses_do_not_stop_it()
    {
        await Running(setUp: vm =>
        {
            vm.WaitingTime = "1";
            vm.LossLimitEnabled = false;
            vm.LossLimit = "1.50";
        });

        LiveTick(7);
        Deriv.Lose(_time.GetUtcNow());
        Pass(TimeSpan.FromMinutes(1));
        LiveTick(7);
        Deriv.Lose(_time.GetUtcNow());

        Assert.True(Vm.IsRunning);
    }

    // ---- automatic stops ----------------------------------------------------------------------

    [Fact]
    public async Task Switching_Trade_Mode_off_stops_it()
    {
        await Running();

        _trade.ToggleCommand.Execute(null);

        Assert.False(Vm.IsRunning);
        Assert.Contains("Trade Mode", Vm.StopReason);
    }

    [Fact]
    public async Task Switching_the_Volatility_index_stops_it()
    {
        await Running();

        _bar.SelectedSymbol = R50;

        Assert.False(Vm.IsRunning);
        Assert.Contains("Volatility index", Vm.StopReason);
    }

    [Fact]
    public async Task A_short_gap_in_the_feed_pauses_it_and_it_goes_on_when_ticks_return()
    {
        await Running();

        _time.Advance(TimeSpan.FromSeconds(6));   // no tick for 6 s: the feed is stale
        Assert.Equal(FeedStatus.Waiting, _bar.Status);
        Assert.True(Vm.IsRunning);
        Assert.Contains("Paused", Vm.StateText);

        LiveTick(3);
        LiveTick(7);
        Assert.Equal(7, Assert.Single(Deriv.Orders).Digit);
    }

    [Fact]
    public async Task Nothing_is_bought_while_the_feed_is_not_live()
    {
        await Running();

        _feed.SetState(ConnectionState.Connecting);
        LiveTick(7);

        Assert.Empty(Deriv.Orders);
        Assert.True(Vm.IsRunning);
    }

    [Fact]
    public async Task A_feed_not_live_for_over_a_minute_stops_it()
    {
        await Running();

        _feed.SetState(ConnectionState.Disconnected);
        _time.Advance(TimeSpan.FromSeconds(59));
        Assert.True(Vm.IsRunning);

        _time.Advance(TimeSpan.FromSeconds(2));
        Assert.False(Vm.IsRunning);
        Assert.Contains("feed", Vm.StopReason);
    }

    [Fact]
    public async Task A_feed_back_in_time_resets_the_minute()
    {
        await Running();

        _feed.SetState(ConnectionState.Disconnected);
        _time.Advance(TimeSpan.FromSeconds(40));
        _feed.SetState(ConnectionState.Streaming);
        LiveTick(3);
        _feed.SetState(ConnectionState.Disconnected);
        _time.Advance(TimeSpan.FromSeconds(40));

        Assert.True(Vm.IsRunning);
    }

    [Fact]
    public async Task Start_waits_until_the_previous_runs_Contract_has_settled()
    {
        await Running();
        LiveTick(7);

        Vm.StopCommand.Execute(null);
        Assert.False(Vm.CanStart);

        Deriv.Lose(_time.GetUtcNow());
        Assert.True(Vm.CanStart);
        Assert.Equal(1, Vm.Losses);   // the old run's result stays in the old run
        Vm.StartCommand.Execute(null);
        Assert.Equal(0, Vm.Losses);
    }

    [Fact]
    public async Task A_new_window_does_not_buy_while_a_closed_windows_Contract_is_still_open()
    {
        await Running();
        LiveTick(7);
        Vm.Dispose();

        using var next = NewWindow();
        Assert.False(next.CanStart);
        Deriv.Win(0.09m, _time.GetUtcNow());
        Assert.True(next.CanStart);
    }

    [Fact]
    public async Task A_failing_recorder_does_not_jam_the_Strategy()
    {
        _recorder.Fail = true;
        await Running(setUp: vm => vm.WaitingTime = "1");
        LiveTick(7);

        Deriv.Win(0.09m, _time.GetUtcNow());
        Pass(TimeSpan.FromMinutes(1));
        LiveTick(7);

        Assert.Equal(2, Deriv.Orders.Count);
    }

    [Fact]
    public async Task An_unknown_result_is_counted_apart_and_stops_the_Strategy()
    {
        await Running();
        LiveTick(7);

        Deriv.Unknown("No answer to the purchase; check the statement on Deriv.", _time.GetUtcNow());

        Assert.Equal((0, 1), (Vm.Rejections, Vm.Unknowns));
        Assert.False(Vm.IsRunning);
        Assert.Contains("statement", Vm.StopReason);
    }

    [Fact]
    public async Task Closing_the_window_stops_it_but_a_bought_Contract_is_still_recorded()
    {
        await Running();
        LiveTick(7);

        Vm.Dispose();
        LiveTick(7);
        Deriv.Win(0.09m, _time.GetUtcNow());

        Assert.Single(Deriv.Orders);
        Assert.Equal(ContractResult.Won, Assert.Single(_recorder.Records).Result);
    }

    // ---- tracking ---------------------------------------------------------------------------

    [Fact]
    public async Task Each_settled_Contract_is_recorded_and_counted()
    {
        await Running(setUp: vm => vm.WaitingTime = "1");

        LiveTick(7);
        Deriv.Win(0.09m, _time.GetUtcNow());
        Pass(TimeSpan.FromMinutes(1));
        LiveTick(7);
        Deriv.Lose(_time.GetUtcNow());

        Assert.Equal(1, Vm.Wins);
        Assert.Equal(1, Vm.Losses);
        Assert.Equal(-0.91m, Vm.NetProfit);
        Assert.Equal("50%", Vm.WinRateText);
        Assert.Equal([ContractResult.Lost, ContractResult.Won], Vm.Contracts.Select(c => c.Result));   // newest first
        var won = _recorder.Records[0];
        Assert.Equal(("DOT1", AccountKind.Demo, "R_100", ContractType.Differs, 7, 1, 1.00m, 1.09m, 0.09m),
            (won.AccountId, won.AccountKind, won.Symbol, won.Type, won.Digit, won.Duration, won.Stake, won.Payout, won.Profit));
    }

    // ---- settings and Start -----------------------------------------------------------------

    [Theory]
    [InlineData("0", "1", WaitingUnit.Minutes)]
    [InlineData("abc", "1", WaitingUnit.Minutes)]
    [InlineData("1", "0.5", WaitingUnit.Minutes)]
    [InlineData("1", "25", WaitingUnit.Hours)]
    public async Task Invalid_settings_are_refused_before_Start(string stake, string waiting, WaitingUnit unit)
    {
        await Ready(SevenIsRareWithDouble());

        Vm.BaseStake = stake;
        Vm.WaitingTime = waiting;
        Vm.WaitingUnit = unit;

        Assert.False(Vm.CanStart);
        Assert.NotEmpty(Vm.ValidationError);
    }

    [Fact]
    public async Task Start_needs_Trade_Mode_on()
    {
        await Ready(SevenIsRareWithDouble());
        Vm.BaseStake = "1";

        _trade.ToggleCommand.Execute(null);

        Assert.False(Vm.CanStart);
    }

    [Fact]
    public async Task The_settings_are_remembered_for_the_next_window()
    {
        await Running(setUp: vm =>
        {
            vm.IsMatches = true;
            vm.BaseStake = "2.50";
            vm.WinCompounding = true;
            vm.Duration = 3;
            vm.WaitingTime = "4";
            vm.WaitingUnit = WaitingUnit.Hours;
            vm.LossLimitEnabled = false;
            vm.LossLimit = "30";
            vm.MinimumAbsence = 8;
            vm.Strategy = StrategyKind.DigitDrought;
            vm.AveragePeriod = 10;
        });

        using var next = NewWindow();

        Assert.Equal((true, "2.50", true, 3, "4", WaitingUnit.Hours, false, "30", 8, StrategyKind.DigitDrought, 10),
            (next.IsMatches, next.BaseStake, next.WinCompounding, next.Duration, next.WaitingTime, next.WaitingUnit,
                next.LossLimitEnabled, next.LossLimit, next.MinimumAbsence, next.Strategy, next.AveragePeriod));
    }

    // ---- Low Frequency Strategy ----------------------------------------------------------------
    // The clock starts at 12:00 UTC, in the 08–16 block. SevenIsRareWithDouble: 7 is 2 of 191 Ticks, about 1%.

    private Task RunningLowFrequency(Action<StrategyViewModel>? setUp = null) => Running(setUp: vm =>
    {
        vm.Strategy = StrategyKind.LowFrequency;
        setUp?.Invoke(vm);
    });

    [Fact]
    public async Task The_Low_Frequency_Strategy_buys_Differs_on_the_rare_digit_from_the_blocks_random_moment_on()
    {
        _random = new FixedRandom(0.5);   // halfway through 12:00–16:00: 14:00
        await RunningLowFrequency();

        Pass(TimeSpan.FromHours(2) - TimeSpan.FromSeconds(4));
        Assert.Empty(Deriv.Orders);
        Assert.StartsWith("Waiting for this block's random moment", Vm.StateText);

        Pass(TimeSpan.FromSeconds(4));
        Assert.Equal(new ContractOrder("R_100", ContractType.Differs, 7, 1, 1.00m), Assert.Single(Deriv.Orders));
        Assert.Contains(_log.Lines, m => m.Contains("random moment at 14:00:00 UTC", StringComparison.Ordinal));
    }

    [Fact]
    public async Task It_buys_once_per_block_and_again_in_the_next_one()
    {
        await RunningLowFrequency();
        LiveTick(1);
        Deriv.Win(0.09m, _time.GetUtcNow());

        Pass(TimeSpan.FromMinutes(30));
        Assert.Single(Deriv.Orders);
        Assert.StartsWith("Done for this block", Vm.StateText);

        Pass(TimeSpan.FromHours(4));   // past 16:00, whose moment is at its start
        Assert.Equal(2, Deriv.Orders.Count);
    }

    [Fact]
    public async Task A_rejected_buy_uses_up_the_block()
    {
        await RunningLowFrequency();
        LiveTick(1);

        Deriv.Reject("Trading is suspended.", _time.GetUtcNow());
        Pass(TimeSpan.FromMinutes(30));

        Assert.True(Vm.IsRunning);
        Assert.Single(Deriv.Orders);
        Pass(TimeSpan.FromHours(4));
        Assert.Equal(2, Deriv.Orders.Count);
    }

    [Fact]
    public async Task A_digit_above_the_Frequency_Threshold_buys_nothing()
    {
        await RunningLowFrequency(vm => vm.FrequencyThreshold = "0.5");   // 7 stays near 1% (2 of 191, then filler ticks)

        Pass(TimeSpan.FromMinutes(1));

        Assert.Empty(Deriv.Orders);
        Assert.StartsWith("Watching for a digit at or below 0.5%", Vm.StateText);
    }

    [Fact]
    public async Task Its_Contracts_are_recorded_under_the_Low_Frequency_Strategy()
    {
        await RunningLowFrequency();
        LiveTick(1);

        Deriv.Win(0.09m, _time.GetUtcNow());

        Assert.Equal(StrategyKind.LowFrequency, Assert.Single(_recorder.Records).Strategy);
        Assert.Equal("Low Frequency", StrategyNames.Of(StrategyKind.LowFrequency));
    }

    [Fact]
    public async Task The_Waiting_Time_and_the_contract_type_do_not_apply_to_it()
    {
        await Ready(SevenIsRareWithDouble());
        Vm.WaitingTime = "";

        Vm.Strategy = StrategyKind.LowFrequency;

        Assert.False(Vm.IsWaitingTimeUsed);
        Assert.False(Vm.IsContractTypeChoosable);
        Assert.True(Vm.CanStart, Vm.ValidationError);
        Vm.Strategy = StrategyKind.Double;
        Assert.Equal("Enter a Waiting Time.", Vm.ValidationError);
    }

    [Fact]
    public async Task A_threshold_must_be_above_0_and_below_100_percent()
    {
        await Ready(SevenIsRareWithDouble());
        Vm.Strategy = StrategyKind.LowFrequency;

        Vm.FrequencyThreshold = "0";
        Assert.False(Vm.CanStart);
        Vm.FrequencyThreshold = "100";
        Assert.False(Vm.CanStart);
        Vm.FrequencyThreshold = "6,5";
        Assert.True(Vm.CanStart, Vm.ValidationError);
    }

    [Fact]
    public async Task Each_Timeline_Length_keeps_its_own_threshold_and_both_are_remembered()
    {
        await RunningLowFrequency(vm =>
        {
            Assert.Equal((1000, "7.5"), (vm.LowFrequencyTimelineLength, vm.FrequencyThreshold));
            vm.LowFrequencyTimelineLength = 250;
            Assert.Equal("6.5", vm.FrequencyThreshold);
            vm.FrequencyThreshold = "6";
            vm.LowFrequencyTimelineLength = 50;
            Assert.Equal("5.2", vm.FrequencyThreshold);
            vm.LowFrequencyTimelineLength = 250;
        });

        using var next = NewWindow();

        Assert.Equal((StrategyKind.LowFrequency, 250, "6"), (next.Strategy, next.LowFrequencyTimelineLength, next.FrequencyThreshold));
        next.LowFrequencyTimelineLength = 1000;
        Assert.Equal("7.5", next.FrequencyThreshold);
    }

    // ---- Digit Drought Strategy ---------------------------------------------------------------

    /// <summary>
    /// 7 never appears, so it is the Least Frequent Digit; the history ends with 4, 5 alternating, so at Average Period
    /// 3 the Jump Volatility is Up +1 and Down −1 around whatever comes next.
    /// </summary>
    private static int[] SevenIsAbsentThenSteps() =>
        [.. Enumerable.Repeat(Fillers, 20).SelectMany(d => d), 4, 5, 4, 5, 4, 5, 4, 5];

    private Task RunningDrought(Action<StrategyViewModel>? setUp = null) => Running(SevenIsAbsentThenSteps(), vm =>
    {
        vm.Strategy = StrategyKind.DigitDrought;
        vm.AveragePeriod = 3;
        setUp?.Invoke(vm);
    });

    [Fact]
    public async Task The_Digit_Drought_Strategy_buys_the_Least_Frequent_Digit_on_any_live_tick()
    {
        await RunningDrought();

        LiveTick(4);   // newest 4, Up +1, Down −1: Jump Landings 5 and 3; 7 is free

        Assert.Equal(new ContractOrder("R_100", ContractType.Differs, 7, 1, 1.00m), Assert.Single(Deriv.Orders));
    }

    [Fact]
    public async Task The_Digit_Drought_Strategy_skips_a_tick_where_the_digit_is_a_Jump_Landing()
    {
        await RunningDrought();

        LiveTick(6);   // 5 → 6 is +1: Up +1, Down −1, Jump Landings 7 and 5
        Assert.Empty(Deriv.Orders);

        LiveTick(5);   // 6 → 5 is −1: Jump Landings 6 and 4
        Assert.Equal(7, Assert.Single(Deriv.Orders).Digit);
    }

    [Theory]
    [InlineData(3, false)]   // Down: the newest three −1s → −1, so 8 − 1 = 7 is a Jump Landing
    [InlineData(20, true)]   // Down: the fillers' −9s (9 → 0) pull it far below −1, so 7 is free
    public async Task The_Digit_Drought_Strategy_uses_its_own_Average_Period(int period, bool buys)
    {
        await RunningDrought(vm => vm.AveragePeriod = period);

        LiveTick(8);

        Assert.Equal(buys ? 1 : 0, Deriv.Orders.Count);
    }

    [Fact]
    public async Task The_Digit_Drought_Strategy_still_waits_the_Waiting_Time()
    {
        await RunningDrought(vm => vm.WaitingTime = "1");

        LiveTick(4);
        Deriv.Win(0.09m, _time.GetUtcNow());
        LiveTick(5);
        Assert.Single(Deriv.Orders);

        Pass(TimeSpan.FromMinutes(1));
        LiveTick(4);
        Assert.Equal(2, Deriv.Orders.Count);
    }

    [Fact]
    public async Task Each_record_names_the_Strategy_that_bought_it()
    {
        await RunningDrought();

        LiveTick(4);
        Deriv.Win(0.09m, _time.GetUtcNow());

        Assert.Equal(StrategyKind.DigitDrought, Assert.Single(_recorder.Records).Strategy);
        Assert.Equal(StrategyKind.DigitDrought, Assert.Single(Vm.Contracts).Strategy);
    }

    [Fact]
    public async Task The_Strategy_cannot_be_changed_during_a_Strategy_Run()
    {
        await Running();

        Vm.Strategy = StrategyKind.DigitDrought;

        Assert.Equal(StrategyKind.Double, Vm.Strategy);
    }

    // ---- Over/Under Strategy ------------------------------------------------------------------

    /// <summary>Every digit of 3–9 twenty times, then 0, 1 and 2 ten times each: 0–2 are the three least frequent.</summary>
    private static int[] LowDigitsAreLeastFrequent() =>
        [.. Enumerable.Repeat(new[] { 3, 4, 5, 6, 7, 8, 9 }, 20).SelectMany(d => d), .. Enumerable.Repeat(new[] { 0, 1, 2 }, 10).SelectMany(d => d)];

    private Task RunningOverUnder(int[] history, Action<StrategyViewModel>? setUp = null) => Running(history, vm =>
    {
        vm.Strategy = StrategyKind.OverUnder;
        setUp?.Invoke(vm);
    });

    [Fact]
    public async Task The_Over_Under_Strategy_buys_Over_2_when_0_1_and_2_are_the_least_frequent_digits()
    {
        await RunningOverUnder(LowDigitsAreLeastFrequent());

        LiveTick(5);   // any digit: the tick's own digit doesn't matter

        Assert.Equal(new ContractOrder("R_100", ContractType.Over, 2, 1, 1.00m), Assert.Single(Deriv.Orders));
    }

    [Fact]
    public async Task The_Over_Under_Strategy_buys_Under_7_when_7_8_and_9_are_the_least_frequent_digits()
    {
        int[] highDigitsAreLeastFrequent =
        [
            .. Enumerable.Repeat(new[] { 0, 1, 2, 3, 4, 5, 6 }, 20).SelectMany(d => d),
            .. Enumerable.Repeat(new[] { 7, 8, 9 }, 10).SelectMany(d => d),
        ];
        await RunningOverUnder(highDigitsAreLeastFrequent);

        LiveTick(3);

        Assert.Equal(new ContractOrder("R_100", ContractType.Under, 7, 1, 1.00m), Assert.Single(Deriv.Orders));
    }

    [Fact]
    public async Task A_tie_with_a_digit_outside_the_three_buys_nothing()
    {
        // 0, 1, 2 and 5 all ten times: 2 is not less frequent than 5.
        int[] tied =
        [
            .. Enumerable.Repeat(new[] { 3, 4, 6, 7, 8, 9 }, 20).SelectMany(d => d),
            .. Enumerable.Repeat(new[] { 0, 1, 2, 5 }, 10).SelectMany(d => d),
        ];
        await RunningOverUnder(tied);

        LiveTick(4);

        Assert.Empty(Deriv.Orders);
    }

    [Fact]
    public async Task The_Over_Under_Strategy_waits_the_Waiting_Time_like_the_others()
    {
        await RunningOverUnder(LowDigitsAreLeastFrequent(), vm => vm.WaitingTime = "1");

        LiveTick(5);
        Deriv.Win(0.36m, _time.GetUtcNow());
        LiveTick(5);
        Assert.Single(Deriv.Orders);

        _time.Advance(TimeSpan.FromSeconds(30));
        LiveTick(5);
        _time.Advance(TimeSpan.FromSeconds(30));
        LiveTick(5);
        Assert.Equal(2, Deriv.Orders.Count);
    }

    [Fact]
    public async Task The_Differs_Matches_toggle_is_only_offered_to_the_Strategies_that_use_it()
    {
        await Ready(LowDigitsAreLeastFrequent());

        Assert.True(Vm.IsContractTypeChoosable);
        Vm.Strategy = StrategyKind.OverUnder;
        Assert.False(Vm.IsContractTypeChoosable);
        Assert.False(Vm.IsDoubleStrategy);         // hides the Minimum Absence
        Assert.False(Vm.IsDigitDroughtStrategy);   // hides the Average Period
        Assert.Contains("Over/Under", Vm.StrategyNameList);
    }

    [Fact]
    public async Task Over_Under_Contracts_are_recorded_under_the_Over_Under_Strategy_and_the_choice_is_remembered()
    {
        await RunningOverUnder(LowDigitsAreLeastFrequent());

        LiveTick(5);
        Deriv.Win(0.36m, _time.GetUtcNow());

        var record = Assert.Single(_recorder.Records);
        Assert.Equal((StrategyKind.OverUnder, ContractType.Over, 2), (record.Strategy, record.Type, record.Digit));
        Assert.Equal("Over 2 · 1t", Assert.Single(Vm.Contracts).ContractText);
        using var next = NewWindow();
        Assert.Equal(StrategyKind.OverUnder, next.Strategy);
    }

    [Fact]
    public async Task A_tie_on_the_Under_side_buys_nothing_either()
    {
        // 7, 8, 9 and 3 all ten times: 7 is not less frequent than 3.
        int[] tied =
        [
            .. Enumerable.Repeat(new[] { 0, 1, 2, 4, 5, 6 }, 20).SelectMany(d => d),
            .. Enumerable.Repeat(new[] { 7, 8, 9, 3 }, 10).SelectMany(d => d),
        ];
        await RunningOverUnder(tied);

        LiveTick(5);

        Assert.Empty(Deriv.Orders);
    }

    [Theory]
    [InlineData(50, true)]     // the newest 50 Ticks have no 0, 1 or 2
    [InlineData(1000, false)]  // over all of them, 0, 1 and 2 are the most frequent
    public async Task The_Over_Under_Strategy_counts_only_the_Timeline_Length(int timelineLength, bool buys)
    {
        int[] history =
        [
            .. Enumerable.Repeat(new[] { 0, 1, 2 }, 40).SelectMany(d => d),
            .. Enumerable.Repeat(new[] { 3, 4, 5, 6, 7, 8, 9 }, 7).SelectMany(d => d),
        ];
        await RunningOverUnder(history, _ => _bar.SelectedTimelineLength = timelineLength);

        LiveTick(5);

        Assert.Equal(buys ? 1 : 0, Deriv.Orders.Count);
    }

    [Fact]
    public async Task The_Over_Under_Strategy_buys_one_Contract_at_a_time()
    {
        await RunningOverUnder(LowDigitsAreLeastFrequent());

        LiveTick(5);
        LiveTick(6);   // the first Contract is still open

        Assert.Single(Deriv.Orders);
    }

    [Fact]
    public async Task The_Over_Under_Strategy_compounds_wins_and_stops_at_the_Loss_Limit()
    {
        await RunningOverUnder(LowDigitsAreLeastFrequent(), vm =>
        {
            vm.WinCompounding = true;
            vm.WaitingTime = "1";
            vm.LossLimit = "1.30";
        });

        LiveTick(5);
        Deriv.Win(0.36m, _time.GetUtcNow());
        Pass(TimeSpan.FromMinutes(1));
        LiveTick(5);
        Assert.Equal(1.36m, Deriv.Orders[^1].Stake);

        Deriv.Lose(_time.GetUtcNow());   // net 0.36 − 1.36 = −1.00: still running
        Assert.True(Vm.IsRunning);
        Pass(TimeSpan.FromMinutes(1));
        LiveTick(5);
        Assert.Equal(1.00m, Deriv.Orders[^1].Stake);
        Deriv.Lose(_time.GetUtcNow());   // net −2.00: past the Loss Limit
        Assert.False(Vm.IsRunning);
    }

    [Fact]
    public async Task The_first_tick_after_a_quiet_spell_is_acted_on()
    {
        await Running();

        _time.Advance(TimeSpan.FromSeconds(6));   // stale: paused
        LiveTick(7);                               // live again, and ends in the Least Frequent Digit

        Assert.Single(Deriv.Orders);
    }

    // ---- Model Strategy -----------------------------------------------------------------------

    /// <summary>R_100's prices per 1.00 of Stake, rounded: Differs 1.09 and Matches 9.50 on every digit, Over 8 6.50.</summary>
    private void PricedTable()
    {
        foreach (var duration in new[] { 1, 2 })
        {
            for (var digit = 0; digit < 10; digit++)
            {
                _payouts.Payouts[new DigitContract(ContractType.Differs, digit, duration)] = 1.09m;
                _payouts.Payouts[new DigitContract(ContractType.Matches, digit, duration)] = 9.50m;
            }
            _payouts.Payouts[new DigitContract(ContractType.Over, 8, duration)] = 6.50m;
        }
    }

    /// <summary><paramref name="digit"/> at <paramref name="chance"/>, the other nine sharing the rest.</summary>
    private static double[] Favouring(int digit, double chance) =>
        [.. Enumerable.Range(0, 10).Select(d => d == digit ? chance : (1 - chance) / 9)];

    private FakeDigitModel AModel(double[] probabilities, string symbolCode = "R_100", int duration = 1, string kind = "gru",
        bool trusted = false, bool? gatePassed = null)
    {
        var model = FakeDigitModel.For(symbolCode, duration, probabilities, kind, trusted, gatePassed);
        _models.Models.Add(model);
        return model;
    }

    private Task RunningModel(Action<StrategyViewModel>? setUp = null) => Running(SevenIsRareWithDouble(), vm =>
    {
        vm.Strategy = StrategyKind.Model;
        setUp?.Invoke(vm);
    });

    [Fact]
    public async Task The_Model_Strategy_buys_the_Contract_with_the_highest_expected_profit_from_the_payout_table()
    {
        PricedTable();
        AModel(Favouring(9, 0.3));
        await RunningModel();

        LiveTick(4);

        // Matches 9: 0.3 × 9.50 − 1 = +1.85; Over 8: 0.3 × 6.50 − 1 = +0.95; Differs 0–8: (1 − 0.7 / 9) × 1.09 − 1 = +0.005
        Assert.Equal(new ContractOrder("R_100", ContractType.Matches, 9, 1, 1.00m), Assert.Single(Deriv.Orders));
    }

    [Fact]
    public async Task A_Contract_the_payout_table_does_not_price_is_never_bought()
    {
        PricedTable();
        _payouts.Payouts.Remove(new DigitContract(ContractType.Matches, 9, 1));
        AModel(Favouring(9, 0.3));
        await RunningModel();

        LiveTick(4);

        Assert.Equal(new ContractOrder("R_100", ContractType.Over, 8, 1, 1.00m), Assert.Single(Deriv.Orders));
    }

    [Fact]
    public async Task The_model_sees_the_features_of_the_bars_Ticks_up_to_the_new_one()
    {
        PricedTable();
        var model = AModel(Favouring(9, 0.3));
        await RunningModel();

        LiveTick(4);

        var features = Assert.Single(model.Seen);
        Assert.Equal(ModelFeatures.Size, features.Count);
        Assert.Equal(SevenIsRareWithDouble().Length + 1, features[0]);   // held: the history and the new Tick
        Assert.Equal(4, features[^1]);                                     // the last of the last 100 digits
    }

    [Theory]
    [InlineData("6", true)]
    [InlineData("7", false)]
    public async Task Nothing_is_bought_below_the_Minimum_Edge(string minimumEdge, bool buys)
    {
        PricedTable();
        AModel(Favouring(0, 0.02));   // best: Differs 0, 0.98 × 1.09 − 1 = +6.82%; Matches 1–9: 0.98 / 9 × 9.50 − 1 = +3.4%
        await RunningModel(vm => vm.MinimumEdge = minimumEdge);

        LiveTick(4);

        if (buys)
            Assert.Equal(new ContractOrder("R_100", ContractType.Differs, 0, 1, 1.00m), Assert.Single(Deriv.Orders));
        else
            Assert.Empty(Deriv.Orders);
    }

    [Fact]
    public async Task The_Minimum_Edge_is_1_percent_unless_changed_from_0_to_50_percent_and_is_remembered()
    {
        PricedTable();
        AModel(Favouring(9, 0.3));
        await Ready(SevenIsRareWithDouble());
        Vm.Strategy = StrategyKind.Model;
        Assert.Equal("1", Vm.MinimumEdge);

        foreach (var wrong in new[] { "50.5", "-1", "" })
        {
            Vm.MinimumEdge = wrong;
            Assert.False(Vm.CanStart);
            Assert.Contains("Minimum Edge", Vm.ValidationError);
        }
        Vm.MinimumEdge = "0";
        Assert.True(Vm.CanStart, Vm.ValidationError);
        Vm.MinimumEdge = "2.5";
        Vm.StartCommand.Execute(null);

        using var next = NewWindow();
        Assert.Equal(("2.5", StrategyKind.Model), (next.MinimumEdge, next.Strategy));
    }

    [Fact]
    public async Task A_wrong_Minimum_Edge_does_not_hold_up_the_other_Strategies()
    {
        _settings.SetString(SettingKeys.StrategyMinimumEdge, "80");   // remembered from an older window

        await Running();   // the Double Strategy, where the Minimum Edge is not shown

        LiveTick(7);
        Assert.Single(Deriv.Orders);
    }

    [Fact]
    public async Task A_model_that_has_not_passed_the_gate_is_refused_on_a_Real_Account()
    {
        PricedTable();
        AModel(Favouring(9, 0.3), trusted: false);
        await Ready(SevenIsRareWithDouble(), Real);

        Vm.Strategy = StrategyKind.Model;

        Assert.False(Vm.CanStart);
        Assert.Equal("Demo only: this model has not beaten the Break-even Rate", Vm.ValidationError);
        Vm.StartCommand.Execute(null);
        Assert.False(Vm.IsRunning);
    }

    [Fact]
    public async Task A_model_that_passed_the_gate_but_did_no_better_than_a_simpler_one_is_refused_on_a_Real_Account()
    {
        PricedTable();
        AModel(Favouring(9, 0.3), trusted: false, gatePassed: true);
        await Ready(SevenIsRareWithDouble(), Real);

        Vm.Strategy = StrategyKind.Model;

        Assert.False(Vm.CanStart);
        Assert.Equal("Demo only: a simpler model did as well as this one", Vm.ValidationError);
        Assert.Contains("the gate passed", Vm.ModelText);
    }

    [Fact]
    public async Task A_model_that_has_not_passed_the_gate_starts_on_a_Demo_Account()
    {
        PricedTable();
        AModel(Favouring(9, 0.3), trusted: false);

        await RunningModel();

        Assert.Contains("Demo only", Vm.ModelText);
    }

    [Fact]
    public async Task A_trusted_model_starts_on_a_Real_Account()
    {
        PricedTable();
        AModel(Favouring(9, 0.3), trusted: true);
        await Ready(SevenIsRareWithDouble(), Real);

        Vm.Strategy = StrategyKind.Model;

        Assert.True(Vm.CanStart, Vm.ValidationError);
        Assert.Contains("passed", Vm.ModelText);
    }

    [Fact]
    public async Task The_model_is_used_only_for_its_own_Volatility_index_and_Duration()
    {
        PricedTable();
        AModel(Favouring(9, 0.3), "R_100", duration: 1);
        await Ready(SevenIsRareWithDouble());
        Vm.Strategy = StrategyKind.Model;
        Assert.Equal([1], Vm.Durations);   // the Durations its models cover
        Assert.True(Vm.CanStart, Vm.ValidationError);

        Vm.Duration = 2;
        Assert.False(Vm.CanStart);
        Assert.Contains("No model fits R_100 at Duration 2", Vm.ValidationError);

        Vm.Duration = 1;
        _bar.SelectedSymbol = R50;
        Assert.False(Vm.CanStart);
        Assert.Contains("No model fits R_50", Vm.ValidationError);
        Assert.Empty(Vm.ModelTitles);
    }

    [Fact]
    public async Task Switching_the_Volatility_index_picks_a_Duration_its_models_cover()
    {
        PricedTable();
        AModel(Favouring(9, 0.3), "R_100", duration: 1);
        AModel(Favouring(9, 0.3), "R_50", duration: 2);
        await Ready(SevenIsRareWithDouble());
        Vm.Strategy = StrategyKind.Model;
        Assert.Equal(1, Vm.Duration);

        _bar.SelectedSymbol = R50;

        Assert.Equal([2], Vm.Durations);
        Assert.Equal(2, Vm.Duration);
        Assert.Equal(["gru model"], Vm.ModelTitles);
    }

    [Fact]
    public async Task Without_prices_for_its_Duration_it_cannot_start()
    {
        AModel(Favouring(9, 0.3));
        await Ready(SevenIsRareWithDouble());

        Vm.Strategy = StrategyKind.Model;

        Assert.False(Vm.CanStart);
        Assert.Contains("payout", Vm.ValidationError);
    }

    [Fact]
    public async Task The_chosen_model_is_the_one_that_buys_and_the_choice_is_remembered()
    {
        PricedTable();
        AModel(Favouring(9, 0.3), kind: "frequency");
        AModel(Favouring(3, 0.3), kind: "gru");
        AModel(Favouring(5, 0.3), duration: 2, kind: "logistic");   // another Duration: not offered at 1
        await RunningModel(vm =>
        {
            Assert.Equal(["frequency model", "gru model"], vm.ModelTitles);
            vm.ModelIndex = 1;
        });

        LiveTick(4);

        Assert.Equal(new ContractOrder("R_100", ContractType.Matches, 3, 1, 1.00m), Assert.Single(Deriv.Orders));
        using var next = NewWindow();
        Assert.Equal(1, next.ModelIndex);
    }

    [Fact]
    public async Task The_Differs_Matches_toggle_is_hidden_for_the_Model_Strategy()
    {
        await Ready(SevenIsRareWithDouble());

        Vm.Strategy = StrategyKind.Model;

        Assert.False(Vm.IsContractTypeChoosable);
        Assert.True(Vm.IsModelStrategy);
        Assert.Contains("Model", Vm.StrategyNameList);
    }

    [Fact]
    public async Task The_Model_Strategy_buys_one_Contract_at_a_time_waits_the_Waiting_Time_and_stops_at_the_Loss_Limit()
    {
        PricedTable();
        AModel(Favouring(9, 0.3));   // every Tick has an edge: Matches 9
        await RunningModel(vm =>
        {
            vm.WaitingTime = "1";
            vm.LossLimitEnabled = true;
            vm.LossLimit = "1.50";
        });

        LiveTick(4);
        LiveTick(4);
        Assert.Single(Deriv.Orders);              // one Contract at a time
        Deriv.Lose(_time.GetUtcNow());            // −1.00

        Pass(TimeSpan.FromSeconds(59));
        Assert.Single(Deriv.Orders);              // the Waiting Time of a minute
        Pass(TimeSpan.FromSeconds(1));
        Assert.Equal(2, Deriv.Orders.Count);
        Deriv.Lose(_time.GetUtcNow());            // −2.00

        Assert.False(Vm.IsRunning);
        Assert.Contains("Loss Limit", Vm.StopReason);
    }

    [Fact]
    public async Task Its_Contracts_are_recorded_under_the_Model_Strategy_and_each_buy_logs_its_probability_and_expected_profit()
    {
        PricedTable();
        AModel(Favouring(9, 0.3));
        await RunningModel();

        LiveTick(4);
        Deriv.Win(8.50m, _time.GetUtcNow());

        Assert.Equal(StrategyKind.Model, Assert.Single(_recorder.Records).Strategy);
        var record = Assert.Single(Vm.Contracts);
        Assert.Equal(("Model", ContractType.Matches, 9, ContractResult.Won), (record.StrategyText, record.Type, record.Digit, record.Result));
        Assert.Contains(_log.Lines, line => line.Contains("Matches 9") && line.Contains("probability 30.0%")
                                            && line.Contains("expected profit +185.0%"));
    }

    [Fact]
    public async Task Closing_the_window_frees_its_models()
    {
        var model = AModel(Favouring(9, 0.3));
        await Ready(SevenIsRareWithDouble());
        _ = Vm.ModelTitles;

        Vm.Dispose();

        Assert.True(model.IsDisposed);
    }
}
