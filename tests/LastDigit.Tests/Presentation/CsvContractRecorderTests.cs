using LastDigit.Core;
using LastDigit.Presentation;
using Microsoft.Extensions.Logging.Abstractions;

namespace LastDigit.Tests.Presentation;

public sealed class CsvContractRecorderTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "lastdigit-csv-" + Guid.NewGuid().ToString("N"));
    private readonly CsvContractRecorder _recorder;

    public CsvContractRecorderTests() =>
        _recorder = new CsvContractRecorder(_folder, NullLogger<CsvContractRecorder>.Instance);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    private static readonly DateTimeOffset Noon = new(2026, 12, 22, 12, 0, 0, TimeSpan.FromHours(2));

    private static ContractRecord Won(DateTimeOffset at) => new(at, at.AddSeconds(2), "DOT1", AccountKind.Demo, StrategyKind.Double, "R_100",
        ContractType.Differs, 7, 1, 1.08m, 1.1739m, 0.0939m, ContractResult.Won, 555, null);

    [Fact]
    public void Each_record_is_appended_under_one_header_with_invariant_numbers_and_ISO_times()
    {
        var culture = Thread.CurrentThread.CurrentCulture;
        Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");   // comma decimals must not leak in
        try
        {
            _recorder.Record(Won(Noon));
            _recorder.Record(Won(Noon.AddMinutes(5)) with { Result = ContractResult.Lost, Payout = 0m, Profit = -1.08m });
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = culture;
        }

        var lines = File.ReadAllLines(_recorder.FileFor(Noon));
        Assert.Equal(
        [
            CsvContractRecorder.Header,
            "2026-12-22T12:00:00+02:00,2026-12-22T12:00:02+02:00,DOT1,Demo,Double,R_100,Differs,7,1,1.08,1.1739,0.0939,Won,555,",
            "2026-12-22T12:05:00+02:00,2026-12-22T12:05:02+02:00,DOT1,Demo,Double,R_100,Differs,7,1,1.08,0.00,-1.08,Lost,555,",
        ], lines);
    }

    [Fact]
    public void A_rejection_reason_with_commas_and_quotes_is_quoted()
    {
        _recorder.Record(Won(Noon) with
        {
            SettledAt = null,
            Payout = null,
            Profit = 0m,
            Result = ContractResult.Rejected,
            ContractId = null,
            Reason = "Stake too low, minimum is \"0.35\"",
        });

        Assert.EndsWith(",,0.00,Rejected,,\"Stake too low, minimum is \"\"0.35\"\"\"", File.ReadAllLines(_recorder.FileFor(Noon))[1]);
    }

    [Fact]
    public void Each_local_day_gets_its_own_file()
    {
        _recorder.Record(Won(Noon));
        _recorder.Record(Won(Noon.AddDays(1)));

        Assert.Equal(2, Directory.GetFiles(_folder, "contracts-*.csv").Length);
        Assert.All(Directory.GetFiles(_folder), f => Assert.Equal(CsvContractRecorder.Header, File.ReadLines(f).First()));
    }

    [Fact]
    public void The_Digit_Drought_Strategy_is_written_by_its_name()
    {
        _recorder.Record(Won(Noon) with { Strategy = StrategyKind.DigitDrought });

        Assert.Contains(",Demo,Digit Drought,R_100,", File.ReadAllLines(_recorder.FileFor(Noon))[1]);
    }

    [Fact]
    public void A_file_of_the_day_with_another_header_is_left_alone_and_a_v2_file_is_started()
    {
        Directory.CreateDirectory(_folder);
        var old = Path.Combine(_folder, "contracts-2026-12-22.csv");
        File.WriteAllLines(old, ["bought_at,settled_at,account", "old row"]);

        _recorder.Record(Won(Noon));
        _recorder.Record(Won(Noon.AddMinutes(1)));

        Assert.Equal(["bought_at,settled_at,account", "old row"], File.ReadAllLines(old));
        var v2 = Path.Combine(_folder, "contracts-2026-12-22-v2.csv");
        Assert.Equal(v2, _recorder.FileFor(Noon));
        Assert.Equal(3, File.ReadAllLines(v2).Length);
        Assert.Equal(CsvContractRecorder.Header, File.ReadLines(v2).First());
    }

    [Theory]
    [InlineData(ContractType.Over, 2, ",Over,2,", "Over 2 · 1t")]
    [InlineData(ContractType.Under, 7, ",Under,7,", "Under 7 · 1t")]
    public void Over_and_Under_Contracts_are_recorded_with_their_barrier(ContractType type, int digit, string csv, string shown)
    {
        var record = Won(Noon) with { Type = type, Digit = digit };

        _recorder.Record(record);

        var lines = File.ReadAllLines(_recorder.FileFor(Noon));
        Assert.Equal(CsvContractRecorder.Header, lines[0]);
        Assert.Contains(csv, lines[1]);
        Assert.Equal(shown, record.ContractText);
    }
}
