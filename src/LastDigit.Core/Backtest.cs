namespace LastDigit.Core;

/// <summary>How a backtest replays a Strategy: what it buys with, and how the run is spaced and stopped.</summary>
/// <param name="Duration">Ticks each Contract runs, counted from the Tick after the purchase.</param>
/// <param name="WaitingTime">Counted from the Quote Time of the Tick that settled the previous Contract; zero for none.</param>
/// <param name="BaseStake">The Stake of every Contract, or the first after a loss with Win Compounding.</param>
/// <param name="LossLimit">The run stops once its net profit is −LossLimit or less; null for no limit.</param>
public sealed record BacktestSettings(
    int Duration,
    TimeSpan WaitingTime,
    decimal BaseStake,
    bool WinCompounding,
    decimal? LossLimit);

/// <summary>One simulated Contract.</summary>
/// <param name="BoughtAt">The Quote Time of the Tick it was bought on.</param>
/// <param name="SettledDigit">The Last Digit of the Tick ending its Duration.</param>
/// <param name="Payout">What 1.00 of Stake pays back on a win, from the payout table; null when it has no price.</param>
/// <param name="Profit">Null when the Contract has no price.</param>
public sealed record BacktestContract(
    DateTimeOffset BoughtAt,
    DigitContract Contract,
    int SettledDigit,
    bool Won,
    decimal Stake,
    decimal? Payout,
    decimal? Profit);

/// <summary>One UTC day of a backtest's Contracts.</summary>
public sealed record BacktestDay(DateOnly Day, int Contracts, int Wins, decimal NetProfit);

/// <summary>The outcome of a backtest.</summary>
/// <param name="LeftOut">Contracts a gap in the Ticks fell within: their outcome is unknown, so they are not counted.</param>
/// <param name="StopReason">Why the run ended before the last Tick (the Loss Limit); null when it ran to the end.</param>
public sealed record BacktestResult(
    IReadOnlyList<BacktestContract> Contracts,
    int LeftOut,
    int TicksReplayed,
    string? StopReason)
{
    public int Count => Contracts.Count;

    public int Wins => Contracts.Count(c => c.Won);

    public int Losses => Count - Wins;

    /// <summary>Contracts without a price: counted in the win rate, not in the profit or the Break-even Rate.</summary>
    public int Unpriced => Contracts.Count(c => c.Payout is null);

    public double? WinRate => Count == 0 ? null : (double)Wins / Count;

    /// <summary>The average Break-even Rate (1 / payout) of the priced Contracts; null when none is priced.</summary>
    public double? BreakEvenRate => Priced.Any() ? Priced.Average(c => 1 / (double)c.Payout!.Value) : null;

    /// <summary>
    /// The chance of at least this many wins among the priced Contracts if each won only at the Break-even Rate:
    /// one-sided binomial, as the digit study's gate. Null when none is priced.
    /// </summary>
    public double? PValue => BreakEvenRate is { } rate
        ? Binomial.UpperTail(Priced.Count(c => c.Won), Priced.Count(), rate)
        : null;

    public decimal NetProfit => Contracts.Sum(c => c.Profit ?? 0m);

    public decimal Staked => Contracts.Where(c => c.Payout is not null).Sum(c => c.Stake);

    /// <summary>The largest fall of the net profit from its highest point so far, as a positive amount.</summary>
    public decimal MaxDrawdown
    {
        get
        {
            decimal net = 0, peak = 0, worst = 0;
            foreach (var contract in Contracts)
            {
                net += contract.Profit ?? 0m;
                peak = Math.Max(peak, net);
                worst = Math.Max(worst, peak - net);
            }
            return worst;
        }
    }

    /// <summary>The Contracts per UTC day, oldest first.</summary>
    public IReadOnlyList<BacktestDay> Days =>
    [
        .. Contracts
            .GroupBy(c => DateOnly.FromDateTime(c.BoughtAt.UtcDateTime))
            .OrderBy(g => g.Key)
            .Select(g => new BacktestDay(g.Key, g.Count(), g.Count(c => c.Won), g.Sum(c => c.Profit ?? 0m))),
    ];

    private IEnumerable<BacktestContract> Priced => Contracts.Where(c => c.Payout is not null);
}

/// <summary>
/// Replays a Strategy over past Ticks as the bar runs it (docs/specs/strategy.md), with the digit study's rules
/// (research/src/digitstudy/backtest.py): one Contract at a time, bought on a Tick and settled on the Last Digit of the
/// Tick ending its Duration; then the Waiting Time from that Tick's Quote Time. A Contract a gap falls within (an interval
/// between Ticks longer than the usual spacing) has no known outcome: it still holds the next one back, but isn't
/// counted. The Strategy sees each Tick's 1000-Tick Window, never a later Tick.
/// </summary>
public static class Backtester
{
    /// <param name="ticks">The replayed Ticks, oldest first. Those before <paramref name="start"/> only fill the Tick Window.</param>
    /// <param name="start">The first Tick the Strategy may buy on.</param>
    /// <param name="pick">What the Strategy wants on the Tick at an index, or null; asked only when it may buy.</param>
    /// <param name="payouts">What 1.00 of Stake pays back on a win, per Contract.</param>
    /// <param name="progress">Receives the share of the Ticks replayed, 0 to 1, now and then.</param>
    public static BacktestResult Run(
        IReadOnlyList<Tick> ticks,
        int start,
        Func<int, StrategyPick?> pick,
        BacktestSettings settings,
        IReadOnlyDictionary<DigitContract, decimal> payouts,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ticks);
        ArgumentNullException.ThrowIfNull(pick);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(payouts);
        ArgumentOutOfRangeException.ThrowIfLessThan(settings.Duration, 1);

        var spacing = UsualSpacing(ticks);
        var contracts = new List<BacktestContract>();
        var leftOut = 0;
        string? stopReason = null;
        var stake = settings.BaseStake;
        decimal net = 0;
        var busyUntil = -1;
        DateTimeOffset? nextAllowed = null;
        var replayed = Math.Max(0, ticks.Count - start);
        var reportEvery = Math.Max(1, replayed / 200);

        for (var i = Math.Max(0, start); i < ticks.Count; i++)
        {
            if ((i - start) % reportEvery == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report((double)(i - start) / Math.Max(1, replayed));
            }
            if (i <= busyUntil || nextAllowed is { } at && ticks[i].QuoteTime < at)
                continue;
            var end = i + settings.Duration;
            if (end >= ticks.Count)
                break;   // its outcome is past the data: nothing more can be bought
            if (pick(i) is not { } wanted)
                continue;

            busyUntil = end;
            nextAllowed = ticks[end].QuoteTime + settings.WaitingTime;
            if (HasGap(ticks, i, end, spacing))
            {
                leftOut++;
                continue;
            }

            var contract = new DigitContract(wanted.Type, wanted.Digit, settings.Duration);
            var digit = ticks[end].LastDigit;
            var won = contract.WinsOn(digit);
            decimal? payout = payouts.TryGetValue(contract, out var p) ? p : null;
            decimal? profit = payout is { } perStake ? won ? Math.Round(stake * perStake, 2) - stake : -stake : null;
            contracts.Add(new BacktestContract(ticks[i].QuoteTime, contract, digit, won, stake, payout, profit));
            net += profit ?? 0m;

            stake = won && settings.WinCompounding && profit is { } gain ? Cents(stake + gain) : settings.BaseStake;
            if (settings.LossLimit is { } limit && net <= -limit)
            {
                stopReason = $"The Loss Limit of {limit:0.00} was reached on {ticks[end].QuoteTime.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC.";
                break;
            }
        }
        progress?.Report(1);
        return new BacktestResult(contracts, leftOut, replayed, stopReason);
    }

    /// <summary>The median interval between Ticks (2 s on R_100); longer ones are gaps.</summary>
    public static TimeSpan UsualSpacing(IReadOnlyList<Tick> ticks)
    {
        ArgumentNullException.ThrowIfNull(ticks);
        if (ticks.Count < 2)
            return TimeSpan.Zero;
        var intervals = new long[ticks.Count - 1];
        for (var i = 1; i < ticks.Count; i++)
            intervals[i - 1] = (ticks[i].QuoteTime - ticks[i - 1].QuoteTime).Ticks;
        Array.Sort(intervals);
        var n = intervals.Length;
        // The median of an even count is the mean of the middle two, as Python's statistics.median.
        var median = n % 2 == 1 ? intervals[n / 2] : (intervals[n / 2 - 1] + intervals[n / 2]) / 2;
        return TimeSpan.FromSeconds(Math.Floor(TimeSpan.FromTicks(median).TotalSeconds));
    }

    /// <summary>Whether an interval between the Ticks from <paramref name="from"/> to <paramref name="to"/> is longer than <paramref name="spacing"/>.</summary>
    private static bool HasGap(IReadOnlyList<Tick> ticks, int from, int to, TimeSpan spacing)
    {
        for (var k = from + 1; k <= to; k++)
        {
            if (ticks[k].QuoteTime - ticks[k - 1].QuoteTime > spacing)
                return true;
        }
        return false;
    }

    private static decimal Cents(decimal value) => Math.Floor(value * 100m) / 100m;
}

/// <summary>The binomial upper tail, as the digit study's gate computes it (research/src/digitstudy/gate.py).</summary>
public static class Binomial
{
    /// <summary>P(X ≥ <paramref name="successes"/>) for X ~ Binomial(<paramref name="trials"/>, <paramref name="probability"/>), summed in log space.</summary>
    public static double UpperTail(int successes, int trials, double probability)
    {
        if (successes <= 0)
            return 1.0;
        if (successes > trials || probability <= 0)
            return 0.0;
        if (probability >= 1)
            return 1.0;
        var logP = Math.Log(probability);
        var logQ = Math.Log(1 - probability);   // log1p(-p): exact enough for the p-values shown
        var term = LogGamma(trials + 1) - LogGamma(successes + 1) - LogGamma(trials - successes + 1)
                   + successes * logP + (trials - successes) * logQ;
        var terms = new List<double> { term };
        for (var k = successes; k < trials; k++)
        {
            // The next term is this one × (trials − k) / (k + 1) × p / q.
            term += Math.Log(trials - k) - Math.Log(k + 1) + logP - logQ;
            terms.Add(term);
            if (k > trials * probability && term < Math.Max(terms[0], terms[^2]) - 50)
                break;   // past the peak and negligible: the rest no longer counts
        }
        var top = terms.Max();
        return Math.Min(1.0, Math.Exp(top) * terms.Sum(t => Math.Exp(t - top)));
    }

    /// <summary>ln Γ(x) for x ≥ 1, by Lanczos (g = 7, 9 terms): about 15 significant digits.</summary>
    public static double LogGamma(double x)
    {
        ReadOnlySpan<double> c =
        [
            0.99999999999980993, 676.5203681218851, -1259.1392167224028, 771.32342877765313, -176.61502916214059,
            12.507343278686905, -0.13857109526572012, 9.9843695780195716e-6, 1.5056327351493116e-7,
        ];
        x -= 1;
        var sum = c[0];
        for (var i = 1; i < 9; i++)
            sum += c[i] / (x + i);
        var t = x + 7.5;
        return 0.5 * Math.Log(2 * Math.PI) + (x + 0.5) * Math.Log(t) - t + Math.Log(sum);
    }
}
