using LastDigit.Core;
using LastDigit.Presentation;

namespace LastDigit.Tests.Presentation;

/// <summary>The tick files <c>digitstudy collect</c> writes (research/src/digitstudy/collector.py), as the backtest reads them.</summary>
public sealed class CsvCollectedTicksTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "lastdigit-ticks-" + Guid.NewGuid().ToString("N"));

    public CsvCollectedTicksTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private void Write(string symbol, string day, string content)
    {
        Directory.CreateDirectory(Path.Combine(_folder, symbol));
        File.WriteAllText(Path.Combine(_folder, symbol, $"ticks-{day}.csv"), content);
    }

    [Fact]
    public void Indices_and_their_days_are_found_by_their_files()
    {
        Write("R_100", "2026-12-02", "quote_time,quote,last_digit\n");
        Write("R_100", "2026-12-01", "quote_time,quote,last_digit\n");
        Write("R_50", "2026-12-01", "quote_time,quote,last_digit\n");
        Directory.CreateDirectory(Path.Combine(_folder, "backtests"));
        File.WriteAllText(Path.Combine(_folder, "R_100", "summary.md"), "");
        File.WriteAllText(Path.Combine(_folder, "R_100", "ticks-not-a-day.csv"), "");

        var source = new CsvCollectedTicks(_folder);

        Assert.Equal(["R_100", "R_50"], source.Symbols());
        Assert.Equal([new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 2)], source.Days("R_100"));
        Assert.Empty(source.Days("R_10"));
        Assert.Empty(new CsvCollectedTicks(Path.Combine(_folder, "missing")).Symbols());
    }

    [Fact]
    public void Ticks_of_the_chosen_days_are_read_in_order_once_with_the_files_Pip_Size()
    {
        // As the collector writes them: quotes at the Pip Size, trailing zeros kept.
        Write("R_50", "2026-12-01", "quote_time,quote,last_digit\n1796083200,349.0100,0\n1796083202,348.9370,0\n");
        Write("R_50", "2026-12-02", "quote_time,quote,last_digit\n1796083202,348.9370,0\n1796169600,350.1234,4\n\n");
        Write("R_50", "2026-12-03", "quote_time,quote,last_digit\n1796256000,351.0000,0\n");

        var range = new CsvCollectedTicks(_folder).Load("R_50", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 2), CancellationToken.None);

        Assert.Equal(new PipSize(4), range.PipSize);
        Assert.Equal([1796083200L, 1796083202L, 1796169600L], range.Ticks.Select(t => t.QuoteTime.ToUnixTimeSeconds()));
        Assert.Equal([0, 0, 4], range.Ticks.Select(t => t.LastDigit));
        Assert.Equal(348.937m, range.Ticks[1].Quote);
    }

    [Fact]
    public void A_file_that_is_not_a_tick_file_is_refused()
    {
        Write("R_100", "2026-12-01", "time,price\n1,2\n");

        Assert.Throws<InvalidDataException>(() =>
            new CsvCollectedTicks(_folder).Load("R_100", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 1), CancellationToken.None));
    }
}
