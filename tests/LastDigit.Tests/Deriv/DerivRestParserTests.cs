using LastDigit.Core;
using LastDigit.Deriv.Trading;

namespace LastDigit.Tests.Deriv;

/// <summary>The docs leave the account object's field names open, so the parser accepts the likely shapes.</summary>
public class DerivRestParserTests
{
    [Theory]
    [InlineData("""{"account_id":"A1","account_type":"demo"}""", AccountKind.Demo)]
    [InlineData("""{"account_id":"A1","account_type":"virtual"}""", AccountKind.Demo)]
    [InlineData("""{"account_id":"A1","account_type":"real"}""", AccountKind.Real)]
    [InlineData("""{"id":"A1","is_virtual":1}""", AccountKind.Demo)]
    [InlineData("""{"id":"A1","is_virtual":false}""", AccountKind.Real)]
    [InlineData("""{"loginid":"VRTC123"}""", AccountKind.Demo)]
    [InlineData("""{"loginid":"CR123"}""", AccountKind.Real)]
    public void The_account_kind_is_read_from_whichever_field_is_present(string account, AccountKind expected)
    {
        var accounts = DerivRestParser.ParseAccounts($$"""{"data":[{{account}}]}""", out _);

        Assert.Equal(expected, Assert.Single(accounts).Kind);
    }

    [Fact]
    public void An_account_of_unknown_kind_counts_as_real_so_it_needs_confirming()
    {
        var accounts = DerivRestParser.ParseAccounts("""[{"account_id":"X9","currency":"EUR"}]""", out var fields);

        Assert.Equal(new Account("X9", AccountKind.Real, "EUR", null), Assert.Single(accounts));
        Assert.Equal(["account_id", "currency"], fields);
    }

    [Fact]
    public void The_one_time_password_url_is_read_from_data()
    {
        var url = DerivRestParser.ParseOtpUrl("""{"data":{"url":"wss://api.derivws.com/trading/v1/options/ws/real?otp=abc"},"meta":{}}""");

        Assert.Equal("/trading/v1/options/ws/real", url.AbsolutePath);
    }

    [Fact]
    public void A_balance_message_is_parsed_exactly()
    {
        var message = LastDigit.Deriv.Protocol.DerivMessageParser.Parse(
            """{"msg_type":"balance","balance":{"balance":"10000.10","currency":"USD","id":"s1"}}""");

        var balance = Assert.IsType<LastDigit.Deriv.Protocol.BalanceMessage>(message);
        Assert.Equal(10000.10m, balance.Balance);
        Assert.Equal("USD", balance.Currency);
    }
}
