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
    public void The_bars_export_prices_what_the_table_does_not_and_a_refusal_prices_nothing()
    {
        File.WriteAllText(Path.Combine(_folder, "payouts-R_10.csv"), """
            contract_type,digit,duration,payout_per_stake,source,missing_reason
            Differs,0,1,1.08,won,
            Matches,4,1,,missing,not exported from the bar yet

            """);
        File.WriteAllText(Path.Combine(_folder, "payouts-export-R_10.csv"), """
            contract_type,digit,duration,stake,ask_price,payout,refusal
            Differs,0,1,1.00,1.00,1.09,
            Matches,4,1,1.00,1.00,8.93,
            Over,2,1,2.00,2.00,3.90,
            Under,9,2,1.00,,,"Trading is suspended, try later."

            """);

        var payouts = new CsvPayoutTableSource(_folder).Load("R_10");

        Assert.Equal(new Dictionary<DigitContract, decimal>
        {
            [new DigitContract(ContractType.Differs, 0, 1)] = 1.08m,   // the table's won price comes first
            [new DigitContract(ContractType.Matches, 4, 1)] = 8.93m,
            [new DigitContract(ContractType.Over, 2, 1)] = 1.95m,      // payout ÷ stake
        }, payouts);
    }

    [Fact]
    public void An_export_alone_prices_an_index_without_a_table()
    {
        File.WriteAllText(Path.Combine(_folder, "payouts-export-1HZ10V.csv"), """
            contract_type,digit,duration,stake,ask_price,payout,refusal
            Differs,3,2,1.00,1.00,1.09,

            """);

        Assert.Equal(1.09m, Assert.Single(new CsvPayoutTableSource(_folder).Load("1HZ10V")).Value);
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
