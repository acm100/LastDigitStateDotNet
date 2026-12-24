namespace LastDigit.Tests;

/// <summary>A Random whose every draw is <paramref name="value"/>, to place random moments where a test wants them.</summary>
internal sealed class FixedRandom(double value) : Random
{
    public override double NextDouble() => value;
}
