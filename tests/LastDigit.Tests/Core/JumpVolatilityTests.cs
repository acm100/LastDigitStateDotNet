using LastDigit.Core;

namespace LastDigit.Tests.Core;

public class JumpVolatilityTests
{
    private static readonly Symbol R100 = new("R_100", "Volatility 100 Index", new PipSize(2));
    private static readonly DateTimeOffset T0 = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    private static Tick[] Ticks(params int[] digits) =>
        [.. digits.Select((d, i) => Tick.Create(R100, T0.AddSeconds(i), 1000m + d / 100m))];

    [Fact]
    public void Jumps_are_signed_differences_of_consecutive_last_digits()
    {
        var points = JumpVolatility.Compute(Ticks(2, 5, 3), period: 5);

        Assert.Null(points[0]);
        Assert.Equal(3, points[1]!.Value.Jump);    // 2 → 5
        Assert.Equal(-2, points[2]!.Value.Jump);   // 5 → 3
    }

    [Fact]
    public void Each_direction_averages_its_own_newest_period_jumps()
    {
        // Jumps: +3 −2 +1 +4 −1 +2 −3 +1 +1 (no zeros).
        var points = JumpVolatility.Compute(Ticks(2, 5, 3, 4, 8, 7, 9, 6, 7, 8), period: 3);

        var last = points[^1]!.Value;
        Assert.Equal(1, last.Up);     // newest 3 up-jumps: +2, +1, +1 → 1.33 → 1
        Assert.Equal(-2, last.Down);  // newest 3 down-jumps: −2, −1, −3 → −2
    }

    [Fact]
    public void A_zero_jump_counts_as_zero_in_both_directions()
    {
        // Jumps: +4 −4 0 0.
        var points = JumpVolatility.Compute(Ticks(1, 5, 1, 1, 1), period: 2);

        Assert.Equal(new JumpVolatilityPoint(0, 2, -2), points[3]);   // up: +4, 0 → 2; down: −4, 0 → −2
        Assert.Equal(new JumpVolatilityPoint(0, 0, 0), points[4]);    // both now hold 0, 0
    }

    [Fact]
    public void Before_a_full_period_the_jumps_seen_so_far_are_averaged()
    {
        var points = JumpVolatility.Compute(Ticks(0, 9), period: 5);

        Assert.Equal(new JumpVolatilityPoint(9, 9, 0), points[1]);   // no down-jump yet → 0
    }

    [Theory]
    [InlineData(2.5, 3)]
    [InlineData(-2.5, -3)]
    [InlineData(1.4, 1)]
    [InlineData(-1.6, -2)]
    public void Averages_round_to_the_nearest_integer_halves_away_from_zero(double value, int expected) =>
        Assert.Equal(expected, JumpVolatility.Round(value));

    [Fact]
    public void Fewer_than_two_ticks_give_no_jumps()
    {
        Assert.Empty(JumpVolatility.Compute([], 5));
        Assert.Equal([null], JumpVolatility.Compute(Ticks(4), 5));
    }
}
