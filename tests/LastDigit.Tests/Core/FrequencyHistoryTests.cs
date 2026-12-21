using LastDigit.Core;

namespace LastDigit.Tests.Core;

public class FrequencyHistoryTests
{
    private static readonly Symbol R100 = new("R_100", "Volatility 100 Index", new PipSize(2));
    private static readonly DateTimeOffset T0 = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    /// <summary>A tick at T0 + <paramref name="second"/> seconds whose last digit is <paramref name="digit"/>.</summary>
    private static Tick At(int second, int digit) => Tick.Create(R100, T0.AddSeconds(second), 1000m + digit / 100m);

    private static double Pct(FrequencyPoint point, int digit) => Math.Round(point.Percentages[digit], 6);

    [Fact]
    public void Each_minute_gets_one_point_with_the_frequencies_at_its_last_tick()
    {
        var h = new FrequencyHistory(R100, length: 4);

        h.Reset([At(0, 1), At(20, 1), At(40, 2), At(60, 3), At(80, 3)]);

        Assert.Equal(2, h.Points.Count);
        Assert.Equal(T0, h.Points[0].Minute);
        Assert.Equal(T0.AddMinutes(1), h.Points[1].Minute);
        // Minute 0 ends with 3 ticks (fewer than the length): 1,1,2.
        Assert.Equal(200.0 / 3, Pct(h.Points[0], 1), 4);
        // Minute 1 ends at the 5th tick; the newest 4 are 1,2,3,3.
        Assert.Equal(25, Pct(h.Points[1], 1));
        Assert.Equal(25, Pct(h.Points[1], 2));
        Assert.Equal(50, Pct(h.Points[1], 3));
    }

    [Fact]
    public void Changing_the_length_recomputes_every_point()
    {
        var h = new FrequencyHistory(R100, length: 4);
        h.Reset([At(0, 1), At(20, 1), At(40, 2), At(60, 3), At(80, 3)]);
        var changes = 0;
        h.Changed += (_, _) => changes++;

        h.SetLength(2);

        Assert.Equal(1, changes);
        Assert.Equal(50, Pct(h.Points[0], 1));   // 1,2
        Assert.Equal(50, Pct(h.Points[0], 2));
        Assert.Equal(100, Pct(h.Points[1], 3));  // 3,3
    }

    [Fact]
    public void A_live_tick_updates_the_current_minute_or_starts_the_next()
    {
        var h = new FrequencyHistory(R100, length: 2);
        h.Reset([At(0, 1), At(10, 2)]);

        Assert.True(h.Add(At(20, 2)));
        Assert.Single(h.Points);
        Assert.Equal(100, Pct(h.Points[0], 2));   // 2,2

        Assert.True(h.Add(At(65, 5)));
        Assert.Equal(2, h.Points.Count);
        Assert.Equal(50, Pct(h.Points[1], 2));    // 2,5
        Assert.Equal(50, Pct(h.Points[1], 5));
    }

    [Fact]
    public void Live_updates_match_a_full_recompute()
    {
        var random = new Random(7);
        var ticks = Enumerable.Range(0, 3000).Select(i => At(i * 2, random.Next(10))).ToList();

        var live = new FrequencyHistory(R100, length: 100, span: TimeSpan.FromMinutes(60), lead: 100);
        live.Reset(ticks.Take(500));
        foreach (var tick in ticks.Skip(500))
            live.Add(tick);

        var full = new FrequencyHistory(R100, length: 100, span: TimeSpan.FromMinutes(60), lead: 100);
        full.Reset(ticks);

        Assert.Equal(full.Points.Count, live.Points.Count);
        for (var i = 0; i < full.Points.Count; i++)
        {
            Assert.Equal(full.Points[i].Minute, live.Points[i].Minute);
            Assert.Equal(full.Points[i].Percentages, live.Points[i].Percentages);
        }
    }

    [Fact]
    public void Points_cover_only_the_span_but_the_first_one_is_counted_over_the_lead()
    {
        var h = new FrequencyHistory(R100, length: 3, span: TimeSpan.FromMinutes(2), lead: 3);

        // Minutes 0–4; the newest tick is in minute 4, so the span starts at minute 2.
        h.Reset([At(0, 9), At(60, 7), At(70, 7), At(80, 7), At(120, 1), At(180, 2), At(240, 3)]);

        Assert.Equal([T0.AddMinutes(2), T0.AddMinutes(3), T0.AddMinutes(4)], h.Points.Select(p => p.Minute));
        Assert.Equal(200.0 / 3, Pct(h.Points[0], 7), 4);   // 7,7,1: the lead before the span counts
        Assert.Equal(At(60, 7).QuoteTime, h.Ticks[0].QuoteTime);   // only the 3-tick lead is kept before the span
    }

    [Fact]
    public void Old_points_drop_off_as_live_ticks_move_the_span()
    {
        var h = new FrequencyHistory(R100, length: 1, span: TimeSpan.FromMinutes(1), lead: 1);
        h.Reset([At(0, 1), At(60, 2)]);
        Assert.Equal(2, h.Points.Count);

        h.Add(At(120, 3));

        Assert.Equal([T0.AddMinutes(1), T0.AddMinutes(2)], h.Points.Select(p => p.Minute));
    }

    [Fact]
    public void Merging_fills_a_gap_and_ignores_ticks_already_held()
    {
        var h = new FrequencyHistory(R100, length: 10);
        h.Reset([At(0, 1), At(180, 1)]);
        Assert.Equal(2, h.Points.Count);

        var added = h.Merge([At(0, 1), At(60, 2), At(120, 3)]);

        Assert.Equal(2, added);
        Assert.Equal(4, h.Points.Count);
        Assert.Equal(25, Pct(h.Points[^1], 2));
    }

    [Fact]
    public void Duplicates_and_other_symbols_are_ignored()
    {
        var h = new FrequencyHistory(R100, length: 10);
        h.Reset([At(0, 1)]);

        Assert.False(h.Add(At(0, 1)));
        Assert.False(h.Add(Tick.Create(new Symbol("R_10", "Volatility 10 Index", new PipSize(3)), T0.AddSeconds(5), 1m)));
        Assert.Single(h.Ticks);
    }
}
