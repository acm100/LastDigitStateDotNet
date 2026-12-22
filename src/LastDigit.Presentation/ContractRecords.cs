using System.Globalization;
using System.Text;
using LastDigit.Core;
using Microsoft.Extensions.Logging;

namespace LastDigit.Presentation;

/// <summary>One settled, rejected or unknown Contract of a Strategy Run, as shown, logged and written to the CSV.</summary>
public sealed record ContractRecord(
    DateTimeOffset BoughtAt,
    DateTimeOffset? SettledAt,
    string AccountId,
    AccountKind AccountKind,
    StrategyKind Strategy,
    string Symbol,
    ContractType Type,
    int Digit,
    int Duration,
    decimal Stake,
    decimal? Payout,
    decimal Profit,
    ContractResult Result,
    long? ContractId,
    string? Reason)
{
    /// <summary>Local time it was bought, e.g. "14:03:27".</summary>
    public string TimeText => BoughtAt.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>"Double", "Digit Drought" or "Over/Under".</summary>
    public string StrategyText => StrategyNames.Of(Strategy);

    /// <summary>"Differs 7 · 1t".</summary>
    public string ContractText => $"{Type} {Digit} · {Duration}t";

    public string StakeText => Stake.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>"+0.09", "−1.00", or empty when no money moved.</summary>
    public string ProfitText => Result is ContractResult.Rejected or ContractResult.Unknown
        ? ""
        : Profit >= 0 ? "+" + Profit.ToString("0.00", CultureInfo.InvariantCulture) : "−" + (-Profit).ToString("0.00", CultureInfo.InvariantCulture);

    public bool IsWin => Result == ContractResult.Won;

    public bool IsLoss => Result == ContractResult.Lost;
}

/// <summary>The Strategies' names as the user sees them, in the window, the log and the CSV.</summary>
public static class StrategyNames
{
    public static string Of(StrategyKind kind) => kind switch
    {
        StrategyKind.DigitDrought => "Digit Drought",
        StrategyKind.OverUnder => "Over/Under",
        _ => "Double",
    };
}

/// <summary>Keeps every Contract record outside the app, e.g. in a CSV file.</summary>
public interface IContractRecorder
{
    /// <summary>Where the records are kept, for the Open folder button.</summary>
    string Folder { get; }

    /// <summary>Stores one record at once. Never throws: a failure is logged.</summary>
    void Record(ContractRecord record);
}

/// <summary>
/// Appends each record to <c>contracts-YYYY-MM-DD.csv</c> (local date) in <see cref="Folder"/>, beside the logs and
/// outside the repository. Invariant format: dot decimals, ISO 8601 times, RFC 4180 quoting. A header starts each new file;
/// a day's file with another header (from an older version of the app) is left alone, and <c>-v2</c>, <c>-v3</c>… follow it.
/// </summary>
public sealed partial class CsvContractRecorder : IContractRecorder
{
    public const string Header =
        "bought_at,settled_at,account,account_type,strategy,symbol,contract_type,digit,duration,stake,payout,profit,result,contract_id,reason";

    private readonly object _gate = new();
    private readonly ILogger<CsvContractRecorder> _logger;

    public CsvContractRecorder(string folder, ILogger<CsvContractRecorder> logger)
    {
        Folder = folder;
        _logger = logger;
    }

    public string Folder { get; }

    /// <summary>The trades folder next to the logs, in the user's local app data.</summary>
    public static string DefaultFolder() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LastDigit", "trades");

    /// <summary>The file a record bought at <paramref name="boughtAt"/> goes to: the day's first file that is new or has this header.</summary>
    public string FileFor(DateTimeOffset boughtAt)
    {
        var day = $"contracts-{boughtAt.ToLocalTime():yyyy-MM-dd}";
        for (var version = 1; ; version++)
        {
            var path = Path.Combine(Folder, version == 1 ? day + ".csv" : $"{day}-v{version}.csv");
            if (!File.Exists(path) || new FileInfo(path).Length == 0 || File.ReadLines(path).FirstOrDefault() == Header)
                return path;
        }
    }

    public void Record(ContractRecord record)
    {
        try
        {
            lock (_gate)
            {
                Directory.CreateDirectory(Folder);
                var path = FileFor(record.BoughtAt);
                var isNew = !File.Exists(path) || new FileInfo(path).Length == 0;
                using var writer = new StreamWriter(path, append: true, new UTF8Encoding(false));
                if (isNew)
                    writer.WriteLine(Header);
                writer.WriteLine(Row(record));
            }
        }
        catch (Exception ex)
        {
            Log.WriteFailed(_logger, ex);   // the record still reaches the window and the log
        }
    }

    public static string Row(ContractRecord r) => string.Join(",",
        Time(r.BoughtAt),
        r.SettledAt is { } settled ? Time(settled) : "",
        Quote(r.AccountId),
        r.AccountKind.ToString(),
        StrategyNames.Of(r.Strategy),
        Quote(r.Symbol),
        r.Type.ToString(),
        r.Digit.ToString(CultureInfo.InvariantCulture),
        r.Duration.ToString(CultureInfo.InvariantCulture),
        Money(r.Stake),
        r.Payout is { } payout ? Money(payout) : "",
        Money(r.Profit),
        r.Result.ToString(),
        r.ContractId?.ToString(CultureInfo.InvariantCulture) ?? "",
        Quote(r.Reason ?? ""));

    private static string Time(DateTimeOffset t) => t.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);

    private static string Money(decimal value) => value.ToString("0.00##", CultureInfo.InvariantCulture);

    private static string Quote(string value) =>
        value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "Writing the contracts CSV failed")]
        public static partial void WriteFailed(ILogger logger, Exception exception);
    }
}
