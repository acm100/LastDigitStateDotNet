using LastDigit.Core;

namespace LastDigit.Tests.Core;

public class PipSizeTests
{
    [Theory]
    [InlineData("1234.55", 2, 5)]
    [InlineData("1234.5", 2, 0)]   // 1234.50: the trailing zero counts
    [InlineData("1234", 2, 0)]     // 1234.00
    [InlineData("1234.567", 3, 7)]
    [InlineData("1234.56", 3, 0)]  // 1234.560
    [InlineData("987", 0, 7)]
    [InlineData("0.01", 2, 1)]
    public void Last_digit_uses_the_quote_written_with_pip_size_decimals(string quote, int decimals, int expected)
    {
        var pip = new PipSize(decimals);

        Assert.Equal(expected, pip.LastDigitOf(decimal.Parse(quote, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Last_digit_tolerates_floating_point_noise_beyond_the_pip()
    {
        // 1234.55 that went through a double could arrive as 1234.5499999999.
        Assert.Equal(5, new PipSize(2).LastDigitOf(1234.5499999999m));
    }

    [Theory]
    [InlineData("0.01", 2)]
    [InlineData("0.001", 3)]
    [InlineData("0.1", 1)]
    [InlineData("1", 0)]
    public void Pip_size_comes_from_the_pip_value(string pip, int expectedDecimals)
    {
        var size = PipSize.FromPipValue(decimal.Parse(pip, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(expectedDecimals, size.Decimals);
    }

    [Fact]
    public void Format_pads_trailing_zeros()
    {
        Assert.Equal("1234.50", new PipSize(2).Format(1234.5m));
    }

    [Fact]
    public void Negative_decimals_are_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PipSize(-1));
    }

    [Theory]
    [InlineData(2, "-0.09", -9)]
    [InlineData(2, "0.01", 1)]
    [InlineData(4, "0.0123", 123)]
    [InlineData(0, "3", 3)]
    public void A_change_in_the_quote_is_counted_in_pips(int decimals, string change, int pips)
    {
        Assert.Equal(pips, new PipSize(decimals).ToPips(decimal.Parse(change, System.Globalization.CultureInfo.InvariantCulture)));
    }
}
