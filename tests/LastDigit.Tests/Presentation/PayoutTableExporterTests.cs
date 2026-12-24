using LastDigit.Core;
using LastDigit.Presentation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LastDigit.Tests.Presentation;

/// <summary>
/// "Export payout table": a price for every digit Contract, asked over Trade Mode's connection and written for the
/// digit study (ticket 02 of the Model Strategy). Trade Mode runs on a scripted connection and a fake clock.
/// </summary>
public sealed class PayoutTableExporterTests : IAsyncDisposable
{
    private static readonly Account Demo = new("DOT1", AccountKind.Demo, "USD", 10000m);
    private static readonly Account Real = new("CR1", AccountKind.Real, "USD", 100m);
    private const string Token = "secret-token-123";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));
    private readonly ScriptedGateway _gateway = new();
    private readonly TradeModeViewModel _trade;
    private readonly PayoutTableExporter _exporter;
    private readonly WrittenLog _log = new();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "lastdigit-payouts-" + Guid.NewGuid().ToString("N"));

    public PayoutTableExporterTests()
    {
        _trade = new TradeModeViewModel(_gateway, new ImmediateDispatcher(), _time, new FakeAppWindows(),
            NullLogger<TradeModeViewModel>.Instance);
        _exporter = new PayoutTableExporter(_trade, _time, _log);
    }

    public async ValueTask DisposeAsync()
    {
        await _trade.DisposeAsync();
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    private Task TradeModeOn(Account account) =>
        _trade.StartAsync(new Login("123", Token, LoginMethod.PersonalToken, null), account, CancellationToken.None);

    /// <summary>Runs the export, letting the fake clock tick one second at a time until it finishes.</summary>
    private async Task<string?> Export()
    {
        var exporting = _exporter.ExportAsync("R_100", _folder, CancellationToken.None);
        for (var second = 0; !exporting.IsCompleted && second < 600; second++)
        {
            await Task.Yield();
            _time.Advance(TimeSpan.FromSeconds(1));
        }
        return await exporting;
    }

    private string[] Rows(string path) => File.ReadAllLines(path);

    [Fact]
    public async Task Every_digit_Contract_Deriv_offers_is_priced_for_1_and_2_ticks_and_written()
    {
        await TradeModeOn(Demo);

        var path = await Export();

        Assert.Equal(Path.Combine(_folder, "payouts-export-R_100.csv"), path);
        var rows = Rows(path!);
        Assert.Equal(PayoutTableExporter.Header, rows[0]);
        Assert.Equal(76, rows.Length - 1);   // (Differs 0–9, Matches 0–9, Over 0–8, Under 1–9) × Durations 1 and 2
        Assert.Contains("Differs,7,1,1.00,1.00,1.09,", rows);
        Assert.Contains("Over,8,2,1.00,1.00,1.09,", rows);
        Assert.DoesNotContain(rows, r => r.StartsWith("Over,9,", StringComparison.Ordinal) || r.StartsWith("Under,0,", StringComparison.Ordinal));
        Assert.Empty(_gateway.Latest!.Orders);   // nothing bought
    }

    [Fact]
    public async Task Prices_are_asked_at_most_one_a_second_to_stay_under_Derivs_limit()
    {
        await TradeModeOn(Demo);

        var exporting = _exporter.ExportAsync("R_100", _folder, CancellationToken.None);
        for (var second = 0; second < 10; second++)
        {
            await Task.Yield();
            _time.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.InRange(_gateway.Latest!.Quoted.Count, 1, 11);
        while (!exporting.IsCompleted)
        {
            await Task.Yield();
            _time.Advance(TimeSpan.FromSeconds(1));
        }
        await exporting;
    }

    [Fact]
    public async Task A_refused_price_is_written_with_Derivs_reason_and_no_payout()
    {
        await TradeModeOn(Demo);
        _gateway.Latest!.Prices = o => o is { Type: ContractType.Matches, Digit: 3, Duration: 2 }
            ? new PriceQuote(null, null, "Trading is suspended, try later.")
            : new PriceQuote(1.00m, 9.50m, null);

        var rows = Rows((await Export())!);

        Assert.Contains("Matches,3,2,1.00,,,\"Trading is suspended, try later.\"", rows);
        Assert.Contains("Matches,4,2,1.00,1.00,9.50,", rows);
    }

    [Fact]
    public async Task It_is_offered_only_in_Trade_Mode_on_a_Demo_Account()
    {
        Assert.False(_exporter.CanExport);

        await TradeModeOn(Real);
        Assert.False(_exporter.CanExport);
        Assert.Null(await Export());
        Assert.False(Directory.Exists(_folder));

        _trade.Stop();
        await TradeModeOn(Demo);
        Assert.True(_exporter.CanExport);
    }

    [Fact]
    public async Task It_stops_writing_nothing_when_Trade_Mode_leaves_the_Demo_Account_midway()
    {
        await TradeModeOn(Demo);
        var demo = _gateway.Latest!;
        var exporting = _exporter.ExportAsync("R_100", _folder, CancellationToken.None);
        await Eventually.True(() => demo.Quoted.Count > 0, "the first price was asked on the Demo Account");
        _time.Advance(TimeSpan.FromSeconds(1));

        _trade.Stop();
        await TradeModeOn(Real);
        for (var second = 0; !exporting.IsCompleted && second < 600; second++)
        {
            await Task.Yield();
            _time.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.Null(await exporting);
        Assert.Empty(_gateway.Latest!.Quoted);   // no price asked on the Real Account
        Assert.InRange(demo.Quoted.Count, 1, 6);
        Assert.False(Directory.Exists(_folder));
        Assert.False(_exporter.IsExporting);
        Assert.Equal("Payout export stopped: Trade Mode left the Demo Account", _exporter.StatusText);
    }

    [Fact]
    public async Task Neither_the_file_nor_the_log_holds_the_token()
    {
        await TradeModeOn(Demo);

        var path = await Export();

        Assert.DoesNotContain(Token, File.ReadAllText(path!), StringComparison.Ordinal);
        Assert.NotEmpty(_log.Lines);
        Assert.DoesNotContain(_log.Lines, line => line.Contains(Token, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_bar_sees_the_progress_then_the_result_which_clears_after_a_while()
    {
        await TradeModeOn(Demo);
        var shown = new List<string>();
        _exporter.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PayoutTableExporter.StatusText))
                shown.Add(_exporter.StatusText);
        };

        await Export();

        Assert.Equal("Payouts 1 of 76", shown[0]);
        Assert.Contains("Payouts 76 of 76", shown);
        Assert.Equal("Payout table saved: 76 prices", _exporter.StatusText);
        Assert.Contains(_log.Lines, line => line.StartsWith("Payout table: pricing 76 Contracts on R_100", StringComparison.Ordinal));

        _time.Advance(PayoutTableExporter.ResultShown);
        await Eventually.True(() => _exporter.StatusText.Length == 0, "the result cleared");
    }

    [Fact]
    public async Task Refused_prices_are_counted_in_the_result()
    {
        await TradeModeOn(Demo);
        _gateway.Latest!.Prices = o => o is { Type: ContractType.Matches, Duration: 2 }
            ? new PriceQuote(null, null, "Trading is suspended, try later.")
            : new PriceQuote(1.00m, 9.50m, null);

        await Export();

        Assert.Equal("Payout table saved: 66 prices, 10 refused (see log)", _exporter.StatusText);
        Assert.Contains(_log.Lines, line => line.EndsWith("Deriv refused 10", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_click_when_not_allowed_says_why_instead_of_doing_nothing()
    {
        await TradeModeOn(Real);

        Assert.Null(await Export());

        Assert.Equal("Payout export needs Trade Mode on a Demo Account", _exporter.StatusText);
        Assert.Contains(_log.Lines, line => line.Contains("only be exported in Trade Mode on a Demo Account", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Export_all_writes_every_indexs_table_in_one_go()
    {
        await TradeModeOn(Demo);

        var exporting = _exporter.ExportAllAsync(["R_10", "1HZ10V"], _folder, CancellationToken.None);
        var progress = new List<string>();
        _exporter.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PayoutTableExporter.StatusText))
                progress.Add(_exporter.StatusText);
        };
        await Drive(exporting);
        var written = await exporting;

        Assert.Equal([Path.Combine(_folder, "payouts-export-R_10.csv"), Path.Combine(_folder, "payouts-export-1HZ10V.csv")], written);
        Assert.All(written, path => Assert.Equal(77, File.ReadAllLines(path).Length));
        Assert.Equal(152, _gateway.Latest!.Quoted.Count);
        Assert.Contains(_gateway.Latest.Quoted, o => o.SymbolCode == "1HZ10V");
        Assert.Contains("Payouts 1HZ10V (2 of 2) 76 of 76", progress);
        Assert.Equal("Payout tables saved: 2 indices", _exporter.StatusText);
        Assert.Empty(_gateway.Latest.Orders);   // nothing bought
    }

    [Fact]
    public async Task Export_all_stops_writing_no_more_when_Trade_Mode_leaves_the_Demo_Account()
    {
        await TradeModeOn(Demo);
        var demo = _gateway.Latest!;
        var exporting = _exporter.ExportAllAsync(["R_10", "R_25"], _folder, CancellationToken.None);
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (demo.Quoted.Count < 80 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(1);
            _time.Advance(TimeSpan.FromSeconds(1));
        }

        _trade.Stop();
        await Drive(exporting);

        Assert.Equal([Path.Combine(_folder, "payouts-export-R_10.csv")], await exporting);
        Assert.False(File.Exists(Path.Combine(_folder, "payouts-export-R_25.csv")));
        Assert.False(_exporter.IsExporting);
    }

    /// <summary>
    /// Ticks the fake clock until <paramref name="task"/> ends, giving real file writes time between ticks: a fixed
    /// number of turns can run out while a write between two indices is still going (at most 30 s of real time).
    /// </summary>
    private async Task Drive(Task task)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!task.IsCompleted && DateTime.UtcNow < deadline)
        {
            await Task.Delay(1);
            _time.Advance(TimeSpan.FromSeconds(1));
        }
        Assert.True(task.IsCompleted, "the export did not finish");
    }

    [Fact]
    public void Only_the_Volatility_indices_are_exported_not_the_Range_Break_ones()
    {
        Symbol[] listed =
        [
            new("R_10", "Volatility 10 Index", new PipSize(3)),
            new("1HZ10V", "Volatility 10 (1s) Index", new PipSize(2)),
            new("RB100", "Range Break 100 Index", new PipSize(1)),
        ];

        Assert.Equal(["R_10", "1HZ10V"], PayoutTableExporter.VolatilityIndices(listed));
    }

    /// <summary>Keeps every message the exporter logs, as written.</summary>
    private sealed class WrittenLog : ILogger<PayoutTableExporter>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Lines.Add(formatter(state, exception));
    }
}
