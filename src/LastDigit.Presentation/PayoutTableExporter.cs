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

    /// <summary>How long the result stays in <see cref="StatusText"/> once the export ends.</summary>
    public static readonly TimeSpan ResultShown = TimeSpan.FromSeconds(20);
    private const decimal Stake = 1.00m;

    private readonly TradeModeViewModel _trade;
    private readonly TimeProvider _time;
    private readonly ILogger<PayoutTableExporter> _logger;
    private int _statusVersion;

    public PayoutTableExporter(TradeModeViewModel trade, TimeProvider time, ILogger<PayoutTableExporter> logger)
    {
        _trade = trade;
        _time = time;
        _logger = logger;
        _trade.PropertyChanged += OnTradeChanged;
    }

    /// <summary>Every digit Contract Deriv offers, for Durations 1 and 2 (<see cref="DigitContract.Offered"/>).</summary>
    public static IReadOnlyList<DigitContract> Contracts { get; } =
        [.. DigitContract.ModelDurations.SelectMany(DigitContract.Offered)];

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
    /// For the bar, so a click on the menu item visibly does something: the progress while the export runs, then its
    /// result (saved, stopped, failed or not allowed) for <see cref="ResultShown"/>; empty otherwise.
    /// </summary>
    [ObservableProperty]
    public partial string StatusText { get; private set; } = "";

    /// <summary>
    /// Prices every Contract of <see cref="Contracts"/> on <paramref name="symbolCode"/> and writes them to
    /// <c>payouts-export-{symbol}.csv</c> in <paramref name="folder"/>. Returns its path, or null when not allowed. It
    /// stops, writing nothing, as soon as Trade Mode leaves the Demo Account, so no price is ever asked on a Real one.
    /// </summary>
    public async Task<string?> ExportAsync(string symbolCode, string folder, CancellationToken cancellationToken)
    {
        if (!CanExport)
        {
            if (!IsExporting)
            {
                Log.NotAllowed(_logger);
                ShowResult("Payout export needs Trade Mode on a Demo Account");
            }
            return null;
        }
        IsExporting = true;
        try
        {
            Log.Started(_logger, Contracts.Count, symbolCode);
            var refused = 0;
            var rows = new StringBuilder(Header).Append('\n');
            for (var i = 0; i < Contracts.Count; i++)
            {
                if (i > 0)
                    await Task.Delay(Spacing, _time, cancellationToken);
                if (!_trade.IsOnDemo)
                {
                    Log.Stopped(_logger);
                    ShowResult("Payout export stopped: Trade Mode left the Demo Account");
                    return null;
                }
                ProgressText = $"{i + 1} of {Contracts.Count}";
                StatusText = $"Payouts {ProgressText}";
                var (type, digit, duration) = Contracts[i];
                var quote = await _trade.QuoteAsync(new ContractOrder(symbolCode, type, digit, duration, Stake), cancellationToken);
                if (quote.Payout is null)
                    refused++;
                rows.Append(Row(type, digit, duration, quote)).Append('\n');
            }

            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, $"payouts-export-{symbolCode}.csv");
            await File.WriteAllTextAsync(path, rows.ToString(), new UTF8Encoding(false), cancellationToken);
            Log.Exported(_logger, Contracts.Count, path, refused);
            ShowResult(refused == 0
                ? $"Payout table saved: {Contracts.Count} prices"
                : $"Payout table saved: {Contracts.Count - refused} prices, {refused} refused (see log)");
            return path;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ShowResult("Payout export failed (see log)");
            throw;
        }
        catch (OperationCanceledException)
        {
            ShowResult("Payout export cancelled");
            throw;
        }
        finally
        {
            IsExporting = false;
            ProgressText = "";
        }
    }

    /// <summary>Shows <paramref name="text"/>, then clears it after <see cref="ResultShown"/> unless something newer replaced it.</summary>
    private void ShowResult(string text)
    {
        StatusText = text;
        var version = ++_statusVersion;
        _ = ClearLaterAsync(version);
    }

    private async Task ClearLaterAsync(int version)
    {
        await Task.Delay(ResultShown, _time);
        if (version == _statusVersion && !IsExporting)
            StatusText = "";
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
        [LoggerMessage(Level = LogLevel.Information, Message = "Payout table: pricing {Count} Contracts on {Symbol}, one a second")]
        public static partial void Started(ILogger logger, int count, string symbol);

        [LoggerMessage(Level = LogLevel.Information, Message = "Payout table: {Count} prices written to {Path}; Deriv refused {Refused}")]
        public static partial void Exported(ILogger logger, int count, string path, int refused);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Payout table: can only be exported in Trade Mode on a Demo Account")]
        public static partial void NotAllowed(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Payout table: stopped, Trade Mode is no longer on a Demo Account; nothing written")]
        public static partial void Stopped(ILogger logger);
    }
}
