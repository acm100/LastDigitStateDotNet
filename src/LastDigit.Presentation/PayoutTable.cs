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
/// payouts</c> from the user's won Contracts and the bar's Demo export). A Contract it lists as missing is not priced.
/// </summary>
public sealed class CsvPayoutTableSource(string folder) : IPayoutTableSource
{
    public const string Header = "contract_type,digit,duration,payout_per_stake,source,missing_reason";

    public IReadOnlyDictionary<DigitContract, decimal> Load(string symbolCode)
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
}
