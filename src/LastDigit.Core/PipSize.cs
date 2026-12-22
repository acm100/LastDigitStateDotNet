namespace LastDigit.Core;

/// <summary>
/// The fixed number of decimal places a <see cref="Symbol"/>'s quotes are written with.
/// Determines the <see cref="Tick.LastDigit"/>: trailing zeros count.
/// </summary>
public readonly record struct PipSize
{
    public const int MaxDecimals = 10;

    public PipSize(int decimals)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(decimals);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(decimals, MaxDecimals);
        Decimals = decimals;
    }

    public int Decimals { get; }

    /// <summary>
    /// Builds a pip size from the smallest price step, as Deriv reports it (0.01 → 2 decimals, 1 → 0).
    /// </summary>
    public static PipSize FromPipValue(decimal pip)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pip);
        var decimals = 0;
        while (pip % 1m != 0m)
        {
            pip *= 10m;
            decimals++;
            if (decimals > MaxDecimals)
                throw new ArgumentOutOfRangeException(nameof(pip), "Pip value has too many decimal places.");
        }
        return new PipSize(decimals);
    }

    /// <summary>
    /// The final digit of <paramref name="quote"/> written with exactly <see cref="Decimals"/> places.
    /// With 2 decimals: 1234.55 → 5, 1234.5 (= 1234.50) → 0.
    /// </summary>
    public int LastDigitOf(decimal quote)
    {
        var scaled = decimal.Round(quote * Pow10(Decimals), 0, MidpointRounding.AwayFromZero);
        return (int)Math.Abs(scaled % 10m);
    }

    /// <summary>A change in the quote counted in pips (the smallest step): with 2 decimals, −0.09 → −9.</summary>
    public int ToPips(decimal change) => (int)(change * Pow10(Decimals));

    /// <summary>The quote as Deriv displays it, e.g. 1234.50.</summary>
    public string Format(decimal quote) =>
        quote.ToString("F" + Decimals, System.Globalization.CultureInfo.InvariantCulture);

    public override string ToString() => $"{Decimals} decimals";

    private static decimal Pow10(int exponent)
    {
        var result = 1m;
        for (var i = 0; i < exponent; i++) result *= 10m;
        return result;
    }
}
