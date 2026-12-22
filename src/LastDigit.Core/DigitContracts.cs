namespace LastDigit.Core;

/// <summary>A digit Contract: its type, predicted digit and Duration in Ticks, without a Stake.</summary>
public sealed record DigitContract(ContractType Type, int Digit, int Duration)
{
    /// <summary>The Durations the digit study and the Model Strategy cover.</summary>
    public static IReadOnlyList<int> ModelDurations { get; } = [1, 2];

    /// <summary>
    /// Every digit Contract Deriv offers at <paramref name="duration"/>, in the digit study's order (payouts.py, OFFERED):
    /// Differs and Matches on 0–9, Over on 0–8 and Under on 1–9 (Over 9 and Under 0 can never win, so Deriv refuses them).
    /// </summary>
    public static IReadOnlyList<DigitContract> Offered(int duration) =>
    [
        .. Enumerable.Range(0, 10).Select(d => new DigitContract(ContractType.Differs, d, duration)),
        .. Enumerable.Range(0, 10).Select(d => new DigitContract(ContractType.Matches, d, duration)),
        .. Enumerable.Range(0, 9).Select(d => new DigitContract(ContractType.Over, d, duration)),
        .. Enumerable.Range(1, 9).Select(d => new DigitContract(ContractType.Under, d, duration)),
    ];

    /// <summary>Whether it wins when its Duration ends on <paramref name="lastDigit"/>.</summary>
    public bool WinsOn(int lastDigit) => Type switch
    {
        ContractType.Differs => lastDigit != Digit,
        ContractType.Matches => lastDigit == Digit,
        ContractType.Over => lastDigit > Digit,
        _ => lastDigit < Digit,
    };

    public override string ToString() => $"{Type} {Digit} · {Duration}t";
}

/// <summary>A Contract the Model Strategy would buy: its chance of winning and its expected profit per 1.00 of Stake.</summary>
public sealed record ContractChoice(DigitContract Contract, double WinProbability, double ExpectedProfit);

/// <summary>The Model Strategy's choice among the digit Contracts.</summary>
public static class ContractChoices
{
    /// <summary>
    /// The priced Contract with the highest expected profit per 1.00 of Stake (the chance of winning times the payout,
    /// less the Stake), given each digit's probability; the first in <see cref="DigitContract.Offered"/> order on a tie.
    /// Null when no Contract is priced.
    /// </summary>
    /// <param name="payouts">What 1.00 of Stake pays back on a win, per Contract (the payout table).</param>
    public static ContractChoice? Best(IReadOnlyList<double> probabilities, IReadOnlyDictionary<DigitContract, decimal> payouts,
        int duration)
    {
        ContractChoice? best = null;
        foreach (var contract in DigitContract.Offered(duration))
        {
            if (!payouts.TryGetValue(contract, out var payout))
                continue;
            var win = Enumerable.Range(0, 10).Where(contract.WinsOn).Sum(d => probabilities[d]);
            var profit = win * (double)payout - 1;
            if (best is null || profit > best.ExpectedProfit)
                best = new ContractChoice(contract, win, profit);
        }
        return best;
    }
}
