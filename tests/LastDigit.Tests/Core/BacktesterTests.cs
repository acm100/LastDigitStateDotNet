using LastDigit.Core;

namespace LastDigit.Tests.Core;

/// <summary>
/// The backtest replays a Strategy as research/src/digitstudy/backtest.py does. On the collected R_100 Ticks it gives
/// the study's own counts (checked by hand on 2026-12-23: Double, Differs, 1t, Waiting Time 1 minute, test period 1:
/// 4,290 Contracts, 3,814 won); these tests pin the rules on small, hand-made sequences.
/// </summary>
public class BacktesterTests
{
    private static readonly Symbol R100 = new("R_100", "Volatility 100 Index", new PipSize(2));
    private static readonly DateTimeOffset T0 = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
    private static readonly DigitContract Differs5 = new(ContractType.Differs, 5, 1);

    /// <summary>One Tick every 2 s with these Last Digits; a null digit is a 10-second gap before the next Tick.</summary>
    private static List<Tick> Ticks(params int?[] digits)
    {
        var ticks = new List<Tick>();
        var at = T0;
        foreach (var digit in digits)
        {
            if (digit is not { } d)
            {
                at = at.AddSeconds(8);
                continue;
            }
            ticks.Add(Tick.Create(R100, at, 1000m + d / 100m));
            at = at.AddSeconds(2);
        }
        return ticks;
    }

    private static BacktestSettings Settings(int duration = 1, double waitingSeconds = 0, decimal stake = 1m, bool compounding = false,
        decimal? lossLimit = null) =>
        new(duration, TimeSpan.FromSeconds(waitingSeconds), stake, compounding, lossLimit);

    private static readonly Dictionary<DigitContract, decimal> DiffersPays = new()
    {
        [Differs5] = 1.09m,
        [new DigitContract(ContractType.Differs, 5, 2)] = 1.09m,
    };

    private static StrategyPick? Always(int _) => new(ContractType.Differs, 5);

    [Fact]
    public void A_Contract_settles_on_the_Tick_ending_its_Duration_and_holds_the_next_one_back()
    {
        var ticks = Ticks(0, 1, 5, 3, 4, 6);

        var result = Backtester.Run(ticks, 0, Always, Settings(duration: 2), DiffersPays);

        // Bought on Tick 0 (settles on Tick 2: a 5, lost), then on Tick 3 (settles on Tick 5: a 6, won); Tick 4 is busy.
        Assert.Equal([T0, T0.AddSeconds(6)], result.Contracts.Select(c => c.BoughtAt));
        Assert.Equal([5, 6], result.Contracts.Select(c => c.SettledDigit));
        Assert.Equal([false, true], result.Contracts.Select(c => c.Won));
    }

    [Fact]
    public void Nothing_is_bought_whose_Duration_runs_past_the_last_Tick()
    {
        var result = Backtester.Run(Ticks(0, 1, 2), 0, Always, Settings(duration: 2), DiffersPays);

        Assert.Single(result.Contracts);
    }

    [Fact]
    public void The_Waiting_Time_counts_from_the_Quote_Time_of_the_settling_Tick()
    {
        var ticks = Ticks(0, 1, 2, 3, 4, 6, 7, 8);

        // Settles on Tick 1 (at 2 s): the next may be bought from 2 s + 6 s = 8 s, which is Tick 4.
        var result = Backtester.Run(ticks, 0, Always, Settings(waitingSeconds: 6), DiffersPays);

        Assert.Equal([T0, T0.AddSeconds(8)], result.Contracts.Select(c => c.BoughtAt).Take(2));
    }

    [Fact]
    public void The_Strategy_is_asked_only_when_it_may_buy_and_not_before_the_start()
    {
        var asked = new List<int>();
        StrategyPick? Spy(int i)
        {
            asked.Add(i);
            return i == 3 ? new StrategyPick(ContractType.Differs, 5) : null;
        }

        Backtester.Run(Ticks(0, 1, 2, 3, 4, 6, 7, 8), 2, Spy, Settings(duration: 2), DiffersPays);

        Assert.Equal([2, 3], asked);   // 4 and 5 are busy; from 6 on, no Contract could settle within the data
    }

    [Fact]
    public void A_Contract_a_gap_falls_within_is_left_out_but_still_holds_the_next_one_back()
    {
        // A gap between Ticks 1 and 2.
        var ticks = Ticks(0, 1, null, 2, 3, 4);

        var result = Backtester.Run(ticks, 1, Always, Settings(duration: 1), DiffersPays);

        // Bought on Tick 1, it would settle after the gap: left out, and Tick 2 is still busy. The next is bought on Tick 3.
        Assert.Equal(1, result.LeftOut);
        Assert.Equal([T0.AddSeconds(14)], result.Contracts.Select(c => c.BoughtAt));
        Assert.Equal(TimeSpan.FromSeconds(2), Backtester.UsualSpacing(ticks));
    }

    [Fact]
    public void Profit_comes_from_the_payout_table_and_a_Contract_without_a_price_counts_only_in_the_win_rate()
    {
        var ticks = Ticks(0, 1, 2, 5, 4, 3);
        var pays = new Dictionary<DigitContract, decimal> { [Differs5] = 1.09m };
        StrategyPick? Mixed(int i) => i == 2 ? new StrategyPick(ContractType.Matches, 5) : new StrategyPick(ContractType.Differs, 5);

        var result = Backtester.Run(ticks, 0, Mixed, Settings(stake: 2m), pays);

        // Differs 5 settled on 1 (won, +0.18), Matches 5 on 5 (won, no price), Differs 5 on 3 (won, +0.18).
        Assert.Equal([0.18m, null, 0.18m], result.Contracts.Select(c => c.Profit));
        Assert.Equal(1, result.Unpriced);
        Assert.Equal(3, result.Wins);
        Assert.Equal(1.0, result.WinRate);
        Assert.Equal(0.36m, result.NetProfit);
        Assert.Equal(1 / 1.09, result.BreakEvenRate!.Value, 12);
    }

    [Fact]
    public void Win_Compounding_grows_the_Stake_by_each_win_in_whole_cents_and_a_loss_resets_it()
    {
        // Each Contract is bought on one Tick and settles on the next: they settle on 1, 1, 5 and 1.
        var ticks = Ticks(0, 1, 0, 1, 0, 5, 0, 1);

        var result = Backtester.Run(ticks, 0, Always, Settings(stake: 1m, compounding: true), DiffersPays);

        // Win +0.09 → 1.09; win 1.09 × 1.09 = 1.1881 → +0.10 (rounded) → 1.19; loss; back to 1.00.
        Assert.Equal([1m, 1.09m, 1.19m, 1m], result.Contracts.Select(c => c.Stake));
        Assert.Equal([0.09m, 0.10m, -1.19m, 0.09m], result.Contracts.Select(c => c.Profit));
        Assert.Equal(1.19m, result.MaxDrawdown);
    }

    [Fact]
    public void The_Loss_Limit_stops_the_run_once_the_net_reaches_it()
    {
        var ticks = Ticks(0, 5, 5, 5, 1, 2);

        var result = Backtester.Run(ticks, 0, Always, Settings(lossLimit: 1.5m), DiffersPays);

        Assert.Equal(2, result.Count);   // two losses: −2.00 ≤ −1.50
        Assert.NotNull(result.StopReason);
    }

    [Fact]
    public void Days_group_the_Contracts_by_UTC_day()
    {
        var late = new DateTimeOffset(2026, 12, 12, 23, 59, 56, TimeSpan.Zero);
        var ticks = Enumerable.Range(0, 5).Select(i => Tick.Create(R100, late.AddSeconds(2 * i), 1000.01m)).ToList();

        var result = Backtester.Run(ticks, 0, Always, Settings(), DiffersPays);

        Assert.Equal(
            [new BacktestDay(new DateOnly(2026, 12, 12), 1, 1, 0.09m), new BacktestDay(new DateOnly(2026, 12, 13), 1, 1, 0.09m)],
            result.Days);
    }

    [Theory]
    // Values from research/src/digitstudy/gate.py's binomial_upper_tail.
    [InlineData(100, 1000, 0.09, 0.14717649377841213)]
    [InlineData(3814, 4290, 0.9174, 0.9999999999580216)]
    [InlineData(560, 600, 0.9, 0.002686296307180603)]
    [InlineData(0, 10, 0.5, 1.0)]
    [InlineData(11, 10, 0.5, 0.0)]
    public void The_p_value_is_the_digit_studys(int successes, int trials, double probability, double expected)
    {
        Assert.Equal(expected, Binomial.UpperTail(successes, trials, probability), 1e-9);
    }

    [Fact]
    public void Cancelling_stops_the_run()
    {
        var ticks = Ticks([.. Enumerable.Range(0, 1000).Select(i => (int?)(i % 10))]);

        Assert.ThrowsAny<OperationCanceledException>(() =>
            Backtester.Run(ticks, 0, Always, Settings(), DiffersPays, cancellationToken: new CancellationToken(canceled: true)));
    }
}
