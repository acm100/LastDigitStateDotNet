using System.Globalization;
using LastDigit.Core;

namespace LastDigit.Presentation;

/// <summary>What each digit Contract pays back on a win, per 1.00 of Stake: the Model Strategy's prices.</summary>
public interface IPayoutTableSource
{
    /// <summary>The priced Contracts on <paramref name="symbolCode"/>; empty when there is no table. Never throws.</summary>
    IReadOnlyDictionary<DigitContract, decimal> Load(string symbolCode);
}

/// <summary>
/// The digit study's payout table, <c>payouts-{symbol}.csv</c> in its research folder (written by <c>digitstudy
/// payouts</c> from the user's won Contracts and the bar's Demo export). A Contract it doesn't price is taken from the
/// bar's Demo export, <c>payouts-export-{symbol}.csv</c>, when that prices it, so an export counts without running
/// <c>digitstudy payouts</c> first. A Contract neither prices is not priced.
/// </summary>
public sealed class CsvPayoutTableSource(string folder) : IPayoutTableSource
{
    public const string Header = "contract_type,digit,duration,payout_per_stake,source,missing_reason";

    public IReadOnlyDictionary<DigitContract, decimal> Load(string symbolCode)
    {
        var payouts = LoadTable(symbolCode);
        foreach (var (contract, payout) in LoadExport(symbolCode))
            payouts.TryAdd(contract, payout);
        return payouts;
    }

    /// <summary>The study's table: the user's won Contracts first, then the export, as <c>digitstudy payouts</c> made it.</summary>
    private Dictionary<DigitContract, decimal> LoadTable(string symbolCode)
    {
        var payouts = new Dictionary<DigitContract, decimal>();
        string[] lines;
        try
        {
            lines = File.ReadAllLines(Path.Combine(folder, $"payouts-{symbolCode}.csv"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return payouts;
        }
        if (lines.Length == 0 || lines[0].Trim() != Header)
            return payouts;
        foreach (var line in lines.Skip(1))
        {
            var cells = line.Split(',');
            if (cells.Length >= 4
                && Enum.TryParse<ContractType>(cells[0], ignoreCase: false, out var type)
                && int.TryParse(cells[1], CultureInfo.InvariantCulture, out var digit)
                && int.TryParse(cells[2], CultureInfo.InvariantCulture, out var duration)
                && decimal.TryParse(cells[3], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var payout)
                && payout > 0)
            {
                payouts[new DigitContract(type, digit, duration)] = payout;
            }
        }
        return payouts;
    }

    /// <summary>The bar's Demo export: payout ÷ stake of every Contract Deriv priced (not refused).</summary>
    private Dictionary<DigitContract, decimal> LoadExport(string symbolCode)
    {
        var payouts = new Dictionary<DigitContract, decimal>();
        string[] lines;
        try
        {
            lines = File.ReadAllLines(Path.Combine(folder, $"payouts-export-{symbolCode}.csv"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return payouts;
        }
        if (lines.Length == 0 || lines[0].Trim() != PayoutTableExporter.Header)
            return payouts;
        foreach (var line in lines.Skip(1))
        {
            // contract_type,digit,duration,stake,ask_price,payout,refusal: a refusal is quoted and may hold commas.
            var cells = line.Split(',');
            if (cells.Length >= 7
                && cells[6].Length == 0
                && Enum.TryParse<ContractType>(cells[0], ignoreCase: false, out var type)
                && int.TryParse(cells[1], CultureInfo.InvariantCulture, out var digit)
                && int.TryParse(cells[2], CultureInfo.InvariantCulture, out var duration)
                && decimal.TryParse(cells[3], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var stake)
                && decimal.TryParse(cells[5], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var payout)
                && stake > 0 && payout > 0)
            {
                payouts[new DigitContract(type, digit, duration)] = payout / stake;
            }
        }
        return payouts;
    }
}
