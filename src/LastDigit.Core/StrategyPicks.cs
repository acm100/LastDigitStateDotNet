namespace LastDigit.Core;

/// <summary>
/// Each Strategy's choice on a Tick of replayed Ticks, for <see cref="Backtester.Run"/>: the Tick at an index and the
/// up to 999 before it form its Tick Window, as in the bar.
/// </summary>
public static class StrategyPicks
{
    /// <summary>The Double Strategy buying <paramref name="type"/> (Differs or Matches).</summary>
    public static Func<int, StrategyPick?> Double(IReadOnlyList<Tick> ticks, ContractType type, int timelineLength, int minimumAbsence) =>
        i => StrategyRules.DoubleDigit(ticks, StrategyRules.WindowStart(i), i, timelineLength, minimumAbsence) is { } digit
            ? new StrategyPick(type, digit)
            : null;

    /// <summary>The Digit Drought Strategy buying <paramref name="type"/> (Differs or Matches).</summary>
    public static Func<int, StrategyPick?> DigitDrought(IReadOnlyList<Tick> ticks, ContractType type, int timelineLength, int averagePeriod) =>
        i => StrategyRules.DigitDroughtDigit(ticks, StrategyRules.WindowStart(i), i, timelineLength, averagePeriod) is { } digit
            ? new StrategyPick(type, digit)
            : null;

    public static Func<int, StrategyPick?> OverUnder(IReadOnlyList<Tick> ticks, int timelineLength) =>
        i => StrategyRules.OverUnder(ticks, StrategyRules.WindowStart(i), i, timelineLength);

    /// <summary>
    /// The Low Frequency Strategy: Differs on the Least Frequent Digit when its Digit Frequency is at or below
    /// <paramref name="thresholdPercent"/>, at most once per Trading Block and not before the block's random moment
    /// (<paramref name="blocks"/>, judged on each Tick's Quote Time). A pick uses up its block, as a buy does.
    /// </summary>
    public static Func<int, StrategyPick?> LowFrequency(IReadOnlyList<Tick> ticks, int timelineLength, decimal thresholdPercent,
        TradingBlocks blocks) =>
        i =>
        {
            var time = ticks[i].QuoteTime;
            if (!blocks.MayBuy(time)
                || StrategyRules.LowFrequencyDigit(ticks, StrategyRules.WindowStart(i), i, timelineLength, thresholdPercent) is not { } digit)
                return null;
            blocks.Use(time);
            return new StrategyPick(ContractType.Differs, digit);
        };

    /// <summary>
    /// The Model Strategy: the priced Contract at <paramref name="duration"/> its model gives the best expected profit,
    /// if that is at least <paramref name="minimumEdge"/> (a share of the Stake).
    /// </summary>
    public static Func<int, StrategyPick?> Model(IReadOnlyList<Tick> ticks, PipSize pipSize, IDigitModel model,
        IReadOnlyDictionary<DigitContract, decimal> payouts, int duration, decimal minimumEdge) =>
        i =>
        {
            var probabilities = model.Predict(ModelFeatures.Compute(ticks, i, pipSize));
            return ContractChoices.Best(probabilities, payouts, duration) is { } best && (decimal)best.ExpectedProfit >= minimumEdge
                ? new StrategyPick(best.Contract.Type, best.Contract.Digit)
                : null;
        };
}
