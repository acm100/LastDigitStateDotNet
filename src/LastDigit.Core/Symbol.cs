namespace LastDigit.Core;

/// <summary>A Deriv market being observed, such as R_100 (Volatility 100 Index).</summary>
/// <param name="Code">Deriv's symbol code, e.g. "R_100". Identifies the symbol.</param>
/// <param name="DisplayName">Human-readable name, e.g. "Volatility 100 Index".</param>
/// <param name="PipSize">Decimal places of this symbol's quotes.</param>
public sealed record Symbol(string Code, string DisplayName, PipSize PipSize)
{
    /// <summary>The default observed symbol. Its pip size is confirmed by Deriv on connect.</summary>
    public static Symbol Default { get; } = new("R_100", "Volatility 100 Index", new PipSize(2));

    public bool Equals(Symbol? other) => other is not null && Code == other.Code;

    public override int GetHashCode() => Code.GetHashCode(StringComparison.Ordinal);

    public override string ToString() => Code;
}
