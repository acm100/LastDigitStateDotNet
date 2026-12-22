using System.ComponentModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using LastDigit.Core;
using Microsoft.Extensions.Logging;

namespace LastDigit.Presentation;

/// <summary>
/// "Export payout table" (docs/specs/model-strategy.md, ticket 02): asks Deriv, over Trade Mode's connection, for the
/// price of every digit Contract it offers, without buying any, and writes them for the digit study. Only on a Demo
/// Account, so the Login is reused and no token ever leaves the app. One price a second keeps it well under Deriv's
/// 80 proposals a minute.
/// </summary>
public sealed partial class PayoutTableExporter : ObservableObject, IDisposable
{
    public const string Header = "contract_type,digit,duration,stake,ask_price,payout,refusal";

    private static readonly TimeSpan Spacing = TimeSpan.FromSeconds(1);
    private const decimal Stake = 1.00m;

    private readonly TradeModeViewModel _trade;
    private readonly TimeProvider _time;
    private readonly ILogger<PayoutTableExporter> _logger;

    public PayoutTableExporter(TradeModeViewModel trade, TimeProvider time, ILogger<PayoutTableExporter> logger)
    {
        _trade = trade;
        _time = time;
        _logger = logger;
        _trade.PropertyChanged += OnTradeChanged;
    }

    /// <summary>
    /// Every digit Contract Deriv offers, for Durations 1 and 2: Differs and Matches on 0–9, Over on 0–8 and Under on
    /// 1–9 (Over 9 and Under 0 can never win, so Deriv refuses them).
    /// </summary>
    public static IReadOnlyList<(ContractType Type, int Digit, int Duration)> Contracts { get; } =
    [
        .. from duration in new[] { 1, 2 }
           from contract in Enumerable.Range(0, 10).Select(d => (ContractType.Differs, d))
               .Concat(Enumerable.Range(0, 10).Select(d => (ContractType.Matches, d)))
               .Concat(Enumerable.Range(0, 9).Select(d => (ContractType.Over, d)))
               .Concat(Enumerable.Range(1, 9).Select(d => (ContractType.Under, d)))
           select (contract.Item1, contract.d, duration),
    ];

    /// <summary>The digit study's folder beside the logs and trades, where the export goes.</summary>
    public static string DefaultFolder() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LastDigit", "research");

    /// <summary>Trade Mode is on a Demo Account and no export is running.</summary>
    public bool CanExport => _trade.IsOnDemo && !IsExporting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanExport))]
    public partial bool IsExporting { get; private set; }

    /// <summary>How far the running export is, e.g. "12 of 76"; empty when none runs.</summary>
    [ObservableProperty]
    public partial string ProgressText { get; private set; } = "";

    /// <summary>
    /// Prices every Contract of <see cref="Contracts"/> on <paramref name="symbolCode"/> and writes them to
    /// <c>payouts-export-{symbol}.csv</c> in <paramref name="folder"/>. Returns its path, or null when not allowed. It
    /// stops, writing nothing, as soon as Trade Mode leaves the Demo Account, so no price is ever asked on a Real one.
    /// </summary>
    public async Task<string?> ExportAsync(string symbolCode, string folder, CancellationToken cancellationToken)
    {
        if (!CanExport)
            return null;
        IsExporting = true;
        try
        {
            var rows = new StringBuilder(Header).Append('\n');
            for (var i = 0; i < Contracts.Count; i++)
            {
                if (i > 0)
                    await Task.Delay(Spacing, _time, cancellationToken);
                if (!_trade.IsOnDemo)
                {
                    Log.Stopped(_logger);
                    return null;
                }
                ProgressText = $"{i + 1} of {Contracts.Count}";
                var (type, digit, duration) = Contracts[i];
                var quote = await _trade.QuoteAsync(new ContractOrder(symbolCode, type, digit, duration, Stake), cancellationToken);
                rows.Append(Row(type, digit, duration, quote)).Append('\n');
            }

            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, $"payouts-export-{symbolCode}.csv");
            await File.WriteAllTextAsync(path, rows.ToString(), new UTF8Encoding(false), cancellationToken);
            Log.Exported(_logger, Contracts.Count, path);
            return path;
        }
        finally
        {
            IsExporting = false;
            ProgressText = "";
        }
    }

    public void Dispose() => _trade.PropertyChanged -= OnTradeChanged;

    private void OnTradeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TradeModeViewModel.IsOnDemo))
            OnPropertyChanged(nameof(CanExport));
    }

    private static string Row(ContractType type, int digit, int duration, PriceQuote quote) => string.Join(",",
        type.ToString(),
        digit.ToString(CultureInfo.InvariantCulture),
        duration.ToString(CultureInfo.InvariantCulture),
        CsvText.Money(Stake),
        quote.AskPrice is { } ask ? CsvText.Money(ask) : "",
        quote.Payout is { } payout ? CsvText.Money(payout) : "",
        CsvText.Field(quote.Refusal ?? ""));

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Payout table: {Count} prices written to {Path}")]
        public static partial void Exported(ILogger logger, int count, string path);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Payout table: stopped, Trade Mode is no longer on a Demo Account; nothing written")]
        public static partial void Stopped(ILogger logger);
    }
}
