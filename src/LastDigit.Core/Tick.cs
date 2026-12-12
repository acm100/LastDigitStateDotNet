namespace LastDigit.Core;

/// <summary>
/// One price quote for a <see cref="Symbol"/>. Identified by its <see cref="QuoteTime"/>:
/// two quotes of the same symbol with the same quote time are the same tick.
/// </summary>
public sealed record Tick
{
    private Tick(string symbolCode, DateTimeOffset quoteTime, decimal quote, int lastDigit)
    {
        SymbolCode = symbolCode;
        QuoteTime = quoteTime;
        Quote = quote;
        LastDigit = lastDigit;
    }

    /// <summary>Code of the symbol this tick belongs to.</summary>
    public string SymbolCode { get; }

    /// <summary>The time Deriv stamped on the tick: when the price happened, not when it was received.</summary>
    public DateTimeOffset QuoteTime { get; }

    public decimal Quote { get; }

    /// <summary>The final digit (0–9) of the quote written with the symbol's pip size.</summary>
    public int LastDigit { get; }

    public static Tick Create(Symbol symbol, DateTimeOffset quoteTime, decimal quote)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        return new Tick(symbol.Code, quoteTime, quote, symbol.PipSize.LastDigitOf(quote));
    }
}
