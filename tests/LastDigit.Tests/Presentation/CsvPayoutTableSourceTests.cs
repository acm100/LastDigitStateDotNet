using LastDigit.Core;
using LastDigit.Presentation;

namespace LastDigit.Tests.Presentation;

/// <summary>The digit study's payout table (research/src/digitstudy/payouts.py), as the Model Strategy reads it.</summary>
public sealed class CsvPayoutTableSourceTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "lastdigit-payouts-" + Guid.NewGuid().ToString("N"));

    public CsvPayoutTableSourceTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Priced_Contracts_are_read_and_missing_ones_left_out()
    {
        // As `digitstudy payouts` writes it (rows taken from a real table, one with a quoted reason).
        File.WriteAllText(Path.Combine(_folder, "payouts-R_100.csv"), """
            contract_type,digit,duration,payout_per_stake,source,missing_reason
            Differs,0,1,1.09,won,
            Matches,4,2,9.5,export,
            Over,8,1,,missing,not exported from the bar yet
            Under,1,2,,missing,"Deriv refused it, twice"

            """);

        var payouts = new CsvPayoutTableSource(_folder).Load("R_100");

        Assert.Equal(new Dictionary<DigitContract, decimal>
        {
            [new DigitContract(ContractType.Differs, 0, 1)] = 1.09m,
            [new DigitContract(ContractType.Matches, 4, 2)] = 9.5m,
        }, payouts);
    }

    [Fact]
    public void Without_a_table_for_the_Volatility_index_nothing_is_priced()
    {
        File.WriteAllText(Path.Combine(_folder, "payouts-R_100.csv"),
            "contract_type,digit,duration,payout_per_stake,source,missing_reason\nDiffers,0,1,1.09,won,\n");

        Assert.Empty(new CsvPayoutTableSource(_folder).Load("R_50"));
        Assert.Empty(new CsvPayoutTableSource(Path.Combine(_folder, "nowhere")).Load("R_100"));
    }

    [Fact]
    public void A_table_in_another_format_prices_nothing()
    {
        File.WriteAllText(Path.Combine(_folder, "payouts-R_100.csv"), "type,digit,payout\nDiffers,0,1.09\n");

        Assert.Empty(new CsvPayoutTableSource(_folder).Load("R_100"));
    }
}
