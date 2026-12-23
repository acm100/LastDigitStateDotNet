using System.Globalization;
using LastDigit.Core;

namespace LastDigit.Presentation;

/// <summary>The Ticks the digit study collected (<c>digitstudy collect</c>), for the backtest.</summary>
public interface ICollectedTicks
{
    /// <summary>The research folder that holds one folder of daily tick files per Volatility index.</summary>
    string Folder { get; }

    /// <summary>The Volatility indices with at least one collected day, by code; empty when none. Never throws.</summary>
    IReadOnlyList<string> Symbols();

    /// <summary>The collected UTC days of <paramref name="symbolCode"/>, oldest first; empty when none. Never throws.</summary>
    IReadOnlyList<DateOnly> Days(string symbolCode);

    /// <summary>
    /// The Ticks of the days from <paramref name="from"/> to <paramref name="to"/> (those collected), oldest first, each
    /// once. Their Pip Size is the one the files were written with.
    /// </summary>
    /// <exception cref="InvalidDataException">A file can't be read as a tick file.</exception>
    CollectedRange Load(string symbolCode, DateOnly from, DateOnly to, CancellationToken cancellationToken);
}

/// <summary>Loaded Ticks and the Pip Size their quotes are written with.</summary>
public sealed record CollectedRange(IReadOnlyList<Tick> Ticks, PipSize PipSize);

/// <summary>
/// The tick files <c>digitstudy collect</c> writes: <c>{folder}/{symbol}/ticks-YYYY-MM-DD.csv</c>, with the columns
/// <c>quote_time</c> (Unix seconds), <c>quote</c> (at the symbol's Pip Size) and <c>last_digit</c>.
/// </summary>
public sealed class CsvCollectedTicks(string folder) : ICollectedTicks
{
    public const string Header = "quote_time,quote,last_digit";
    private const string Prefix = "ticks-";

    public string Folder { get; } = folder;

    public IReadOnlyList<string> Symbols()
    {
        try
        {
            return [.. new DirectoryInfo(Folder).EnumerateDirectories()
                .Where(d => d.EnumerateFiles(Prefix + "*.csv").Any(f => DayOf(f.Name) is not null))
                .Select(d => d.Name)
                .Order(StringComparer.Ordinal)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return [];
        }
    }

    public IReadOnlyList<DateOnly> Days(string symbolCode)
    {
        try
        {
            return [.. new DirectoryInfo(Path.Combine(Folder, symbolCode)).EnumerateFiles(Prefix + "*.csv")
                .Select(f => DayOf(f.Name))
                .OfType<DateOnly>()
                .Order()];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return [];
        }
    }

    public CollectedRange Load(string symbolCode, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var ticks = new List<Tick>();
        int? decimals = null;
        Symbol? symbol = null;
        foreach (var day in Days(symbolCode).Where(d => d >= from && d <= to))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = Path.Combine(Folder, symbolCode, $"{Prefix}{day:yyyy-MM-dd}.csv");
            using var reader = new StreamReader(path);
            if (reader.ReadLine()?.Trim() != Header)
                throw new InvalidDataException($"{Path.GetFileName(path)} is not a tick file of the digit study.");
            while (reader.ReadLine() is { } line)
            {
                if (line.Length == 0)
                    continue;
                var cells = line.Split(',');
                if (cells.Length < 2
                    || !long.TryParse(cells[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds)
                    || !decimal.TryParse(cells[1], NumberStyles.Number, CultureInfo.InvariantCulture, out var quote))
                    throw new InvalidDataException($"{Path.GetFileName(path)} has a line that is not a Tick: {line}");
                if (symbol is null)
                {
                    // The quotes are written at the symbol's Pip Size, so the first one gives it.
                    var point = cells[1].IndexOf('.', StringComparison.Ordinal);
                    decimals = point < 0 ? 0 : cells[1].Length - point - 1;
                    symbol = new Symbol(symbolCode, symbolCode, new PipSize(decimals.Value));
                }
                var tick = Tick.Create(symbol, DateTimeOffset.FromUnixTimeSeconds(seconds), quote);
                if (ticks.Count == 0 || tick.QuoteTime > ticks[^1].QuoteTime)
                    ticks.Add(tick);   // a duplicate or an older Tick is kept once, in order
            }
        }
        return new CollectedRange(ticks, new PipSize(decimals ?? Symbol.Default.PipSize.Decimals));
    }

    private static DateOnly? DayOf(string fileName) =>
        fileName.StartsWith(Prefix, StringComparison.Ordinal) && fileName.EndsWith(".csv", StringComparison.Ordinal)
        && DateOnly.TryParseExact(fileName[Prefix.Length..^4], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day
            : null;
}
