using LastDigit.Core;

namespace LastDigit.Tests.Core;

public class TickWindowTests
{
    private static readonly Symbol R100 = new("R_100", "Volatility 100 Index", new PipSize(2));
    private static readonly Symbol R10 = new("R_10", "Volatility 10 Index", new PipSize(3));
    private static readonly DateTimeOffset T0 = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    /// <summary>A tick at T0 + <paramref name="second"/> seconds whose last digit is <paramref name="digit"/>.</summary>
    private static Tick At(int second, int digit, Symbol? symbol = null) =>
        Tick.Create(symbol ?? R100, T0.AddSeconds(second), 1000m + digit / 100m);

    private static int[] Seconds(TickWindow w) => w.Ticks.Select(t => (int)(t.QuoteTime - T0).TotalSeconds).ToArray();

    [Fact]
    public void Newer_ticks_are_appended_in_order()
    {
        var w = new TickWindow(R100);

        Assert.Equal(TickAddResult.Appended, w.Add(At(1, 3)));
        Assert.Equal(TickAddResult.Appended, w.Add(At(2, 4)));

        Assert.Equal([1, 2], Seconds(w));
        Assert.Equal(1, w.CountOf(3));
        Assert.Equal(1, w.CountOf(4));
    }

    [Fact]
    public void A_tick_with_an_existing_quote_time_is_a_duplicate_and_not_counted()
    {
        var w = new TickWindow(R100);
        w.Add(At(1, 3));

        Assert.Equal(TickAddResult.Duplicate, w.Add(At(1, 3)));
        Assert.Equal(1, w.Count);
        Assert.Equal(1, w.CountOf(3));
    }

    [Fact]
    public void A_duplicate_in_the_middle_is_detected()
    {
        var w = new TickWindow(R100);
        w.Add(At(1, 1)); w.Add(At(2, 2)); w.Add(At(3, 3));

        Assert.Equal(TickAddResult.Duplicate, w.Add(At(2, 9)));
        Assert.Equal(0, w.CountOf(9));
    }

    [Fact]
    public void A_late_tick_is_inserted_in_quote_time_order()
    {
        var w = new TickWindow(R100);
        w.Add(At(4, 1));
        w.Add(At(6, 2));

        Assert.Equal(TickAddResult.Inserted, w.Add(At(5, 7)));

        Assert.Equal([4, 5, 6], Seconds(w));
        Assert.Equal(1, w.CountOf(7));
    }

    [Fact]
    public void A_late_tick_older_than_all_is_inserted_first_while_there_is_room()
    {
        var w = new TickWindow(R100, capacity: 3);
        w.Add(At(5, 1));

        Assert.Equal(TickAddResult.Inserted, w.Add(At(2, 2)));
        Assert.Equal([2, 5], Seconds(w));
    }

    [Fact]
    public void When_full_the_oldest_tick_is_dropped_and_its_digit_uncounted()
    {
        var w = new TickWindow(R100, capacity: 3);
        w.Add(At(1, 9)); w.Add(At(2, 2)); w.Add(At(3, 3));

        w.Add(At(4, 4));

        Assert.Equal([2, 3, 4], Seconds(w));
        Assert.Equal(0, w.CountOf(9));
        Assert.Equal(3, w.GetStatistics().Total);
    }

    [Fact]
    public void When_full_a_late_tick_is_inserted_and_the_oldest_dropped()
    {
        var w = new TickWindow(R100, capacity: 3);
        w.Add(At(1, 1)); w.Add(At(3, 3)); w.Add(At(4, 4));

        Assert.Equal(TickAddResult.Inserted, w.Add(At(2, 2)));

        Assert.Equal([2, 3, 4], Seconds(w));
        Assert.Equal(0, w.CountOf(1));
    }

    [Fact]
    public void When_full_a_tick_older_than_all_is_too_old()
    {
        var w = new TickWindow(R100, capacity: 2);
        w.Add(At(5, 5)); w.Add(At(6, 6));

        Assert.Equal(TickAddResult.TooOld, w.Add(At(1, 1)));
        Assert.Equal([5, 6], Seconds(w));
    }

    [Fact]
    public void Ticks_of_another_symbol_are_rejected()
    {
        var w = new TickWindow(R100);

        Assert.Equal(TickAddResult.WrongSymbol, w.Add(At(1, 1, R10)));
        Assert.Equal(0, w.Count);
    }

    [Fact]
    public void Reset_orders_deduplicates_filters_and_keeps_the_newest()
    {
        var w = new TickWindow(R100, capacity: 3);
        w.Add(At(100, 9));

        w.Reset([At(5, 5), At(1, 1), At(3, 3), At(3, 3), At(4, 4), At(2, 2, R10)]);

        Assert.Equal([3, 4, 5], Seconds(w));
        Assert.Equal(0, w.CountOf(9));
        Assert.Equal(0, w.CountOf(1));
        Assert.Equal(1, w.CountOf(3));
    }

    [Fact]
    public void Default_capacity_is_one_thousand()
    {
        var w = new TickWindow(R100);
        for (var i = 0; i < 1500; i++) w.Add(At(i, i % 10));

        Assert.Equal(1000, w.Count);
        Assert.Equal(500, (int)(w.Ticks[0].QuoteTime - T0).TotalSeconds);
        Assert.All(Enumerable.Range(0, 10), d => Assert.Equal(100, w.CountOf(d)));
    }

    [Fact]
    public void Changes_are_reported_with_the_position_of_the_new_tick()
    {
        var w = new TickWindow(R100, capacity: 3);
        var changes = new List<TickWindowChange>();
        w.Changed += (_, c) => changes.Add(c);

        w.Reset([At(1, 1), At(3, 3)]);
        w.Add(At(4, 4));        // appended at 2, now full
        w.Add(At(2, 2));        // inserted between 1 and 3, then 1 evicted → index 0
        w.Add(At(4, 4));        // duplicate: no change

        Assert.Equal(
            [
                new TickWindowChange(TickWindowChangeKind.Reset, -1, false),
                new TickWindowChange(TickWindowChangeKind.Appended, 2, false),
                new TickWindowChange(TickWindowChangeKind.Inserted, 0, true),
            ],
            changes);
    }

    [Fact]
    public void Statistics_can_count_only_the_newest_ticks()
    {
        var w = new TickWindow(R100);
        w.Add(At(1, 7)); w.Add(At(2, 7)); w.Add(At(3, 1)); w.Add(At(4, 2));

        var newest2 = w.GetStatistics(2);

        Assert.Equal(2, newest2.Total);
        Assert.Equal(0, newest2[7].Count);
        Assert.Equal(50.0, newest2[1].Percentage);
        Assert.Equal(4, w.GetStatistics(10).Total);   // more than held: all of them
    }
}
