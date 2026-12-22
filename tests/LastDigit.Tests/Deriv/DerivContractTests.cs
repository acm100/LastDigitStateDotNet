using System.Net;
using System.Text.RegularExpressions;
using LastDigit.Core;
using LastDigit.Deriv;
using LastDigit.Deriv.Trading;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LastDigit.Tests.Deriv;

/// <summary>
/// Buying Contracts on the trade connection, against a fake Deriv server whose answers follow Deriv's response schemas
/// (proposal, buy, proposal_open_contract; checked 2026-12-22: open-contract amounts are strings, flags are 0/1).
/// </summary>
public sealed partial class DerivContractTests : IAsyncLifetime
{
    private static readonly Account Demo = new("DOT90001", AccountKind.Demo, "USD", 10000m);
    private static readonly ContractOrder Differs7 = new("R_100", ContractType.Differs, 7, 1, 1.00m);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeHttp _http = new();
    private readonly FakeTransportFactory _transports = new();
    private readonly DerivTradingGateway _gateway;
    private ITradeConnection _connection = null!;

    public DerivContractTests()
    {
        _gateway = new DerivTradingGateway(new DerivOptions(), new HttpClient(_http), new NoBrowser(), _transports, _time,
            NullLoggerFactory.Instance);
        _http.On(HttpMethod.Post, $"/accounts/{Demo.Id}/otp", HttpStatusCode.OK, """{"data":{"url":"wss://x/ws/demo?otp=one"}}""");
    }

    public async Task InitializeAsync() =>
        _connection = await _gateway.ConnectAsync(new Login("123", "token", LoginMethod.PersonalToken, null), Demo, CancellationToken.None);

    public async Task DisposeAsync() => await _connection.DisposeAsync();

    private FakeTransport Server => _transports.Latest;

    /// <summary>Waits until the connection sent a message containing <paramref name="fragment"/>; returns its req_id.</summary>
    private async Task<int> Sent(string fragment, FakeTransport? server = null)
    {
        server ??= Server;
        string? message = null;
        await Eventually.True(() => (message = server.Sent.LastOrDefault(m => m.Contains(fragment, StringComparison.Ordinal))) is not null,
            $"{fragment} is sent");
        return int.Parse(ReqId().Match(message!).Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string Proposal(int reqId, string id = "prop-1", string askPrice = "1", string payout = "1.09") =>
        "{\"msg_type\":\"proposal\",\"req_id\":" + reqId + ",\"echo_req\":{},\"proposal\":{\"id\":\"" + id +
        "\",\"ask_price\":" + askPrice + ",\"payout\":" + payout +
        ",\"spot\":1234.56,\"spot_time\":1,\"date_start\":1,\"longcode\":\"x\"}}";

    private static string Bought(int reqId, long contractId = 555) =>
        "{\"msg_type\":\"buy\",\"req_id\":" + reqId + ",\"echo_req\":{},\"buy\":{\"contract_id\":" + contractId +
        ",\"buy_price\":1,\"payout\":1.09,\"balance_after\":9999,\"transaction_id\":9,\"start_time\":1," +
        "\"purchase_time\":1766404800,\"longcode\":\"x\",\"shortcode\":\"x\"}}";

    /// <summary>An open-contract update as the schema has it: amounts as strings, is_sold as 0/1.</summary>
    private static string Open(int? reqId, long contractId, string status, int isSold, string profit, string? sellPrice) =>
        "{\"msg_type\":\"proposal_open_contract\",\"req_id\":" + (reqId?.ToString() ?? "null") +
        ",\"echo_req\":{},\"subscription\":{\"id\":\"poc-sub\"},\"proposal_open_contract\":{\"contract_id\":" + contractId +
        ",\"status\":\"" + status + "\",\"is_sold\":" + isSold + ",\"is_expired\":" + isSold +
        ",\"buy_price\":\"1.00\",\"profit\":\"" + profit + "\",\"sell_price\":" + (sellPrice is null ? "null" : "\"" + sellPrice + "\"") +
        ",\"sell_time\":" + (isSold == 1 ? "1766404802" : "null") + "}}";

    private static string Error(int reqId, string msgType, string code, string message) =>
        "{\"msg_type\":\"" + msgType + "\",\"req_id\":" + reqId + ",\"echo_req\":{},\"error\":{\"code\":\"" + code +
        "\",\"message\":\"" + message + "\"}}";

    [Fact]
    public async Task A_Differs_Contract_is_priced_bought_by_proposal_id_and_followed_until_it_settles()
    {
        var buying = _connection.BuyAsync(Differs7, CancellationToken.None);

        var proposal = await Sent("\"proposal\":1");
        var request = Server.Sent.Single(m => m.Contains("\"proposal\":1", StringComparison.Ordinal));
        Assert.Contains("\"contract_type\":\"DIGITDIFF\"", request);
        Assert.Contains("\"barrier\":\"7\"", request);
        Assert.Contains("\"duration\":1", request);
        Assert.Contains("\"duration_unit\":\"t\"", request);
        Assert.Contains("\"basis\":\"stake\"", request);
        Assert.Contains("\"amount\":1.00", request);
        Assert.Contains("\"currency\":\"USD\"", request);
        Assert.Contains("\"underlying_symbol\":\"R_100\"", request);
        Server.ServerSends(Proposal(proposal, askPrice: "1"));

        var buy = await Sent("\"buy\":\"prop-1\"");
        Assert.Contains("\"price\":1", Server.Sent.Single(m => m.Contains("\"buy\":", StringComparison.Ordinal)));
        Server.ServerSends(Bought(buy));

        var follow = await Sent("\"proposal_open_contract\":1");
        Assert.Contains("\"contract_id\":555", Server.Sent.Single(m => m.Contains("proposal_open_contract", StringComparison.Ordinal)));
        Server.ServerSends(Open(follow, 555, "open", 0, "0.05", null));
        Assert.False(buying.IsCompleted);
        Server.ServerSends(Open(null, 555, "won", 1, "0.09", "1.09"));

        var outcome = await buying;
        Assert.Equal(ContractResult.Won, outcome.Result);
        Assert.Equal(1.00m, outcome.Stake);
        Assert.Equal(1.09m, outcome.Payout);
        Assert.Equal(0.09m, outcome.Profit);
        Assert.Equal(555, outcome.ContractId);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1766404802), outcome.SettledAt);
        await Sent("\"forget\":\"poc-sub\"");
    }

    [Fact]
    public async Task A_Matches_Contract_asks_for_DIGITMATCH_and_a_loss_pays_nothing()
    {
        var buying = _connection.BuyAsync(Differs7 with { Type = ContractType.Matches }, CancellationToken.None);

        var proposal = await Sent("\"contract_type\":\"DIGITMATCH\"");
        Server.ServerSends(Proposal(proposal, payout: "9.5"));
        Server.ServerSends(Bought(await Sent("\"buy\":")));
        Server.ServerSends(Open(await Sent("\"proposal_open_contract\":1"), 555, "lost", 1, "-1.00", "0.00"));

        var outcome = await buying;
        Assert.Equal(ContractResult.Lost, outcome.Result);
        Assert.Equal(0m, outcome.Payout);
        Assert.Equal(-1.00m, outcome.Profit);
    }

    [Theory]
    [InlineData(ContractType.Over, 2, "DIGITOVER")]
    [InlineData(ContractType.Under, 7, "DIGITUNDER")]
    [InlineData(ContractType.Differs, 7, "DIGITDIFF")]
    public async Task Each_contract_type_is_proposed_as_its_own_Deriv_type_with_the_digit_as_barrier(
        ContractType type, int digit, string derivType)
    {
        var buying = _connection.BuyAsync(new ContractOrder("R_100", type, digit, 1, 1.00m), CancellationToken.None);

        var proposal = await Sent("\"proposal\":1");
        var request = Server.Sent.Single(m => m.Contains("\"proposal\":1", StringComparison.Ordinal));
        Assert.Contains($"\"contract_type\":\"{derivType}\"", request);
        Assert.Contains($"\"barrier\":\"{digit}\"", request);

        Server.ServerSends(Proposal(proposal, payout: "1.36"));
        Server.ServerSends(Bought(await Sent("\"buy\":")));
        Server.ServerSends(Open(await Sent("\"proposal_open_contract\":1"), 555, "won", 1, "0.36", "1.36"));
        Assert.Equal(ContractResult.Won, (await buying).Result);
    }

    [Fact]
    public async Task A_price_is_asked_for_without_buying_and_gives_the_payout()
    {
        var quoting = _connection.QuoteAsync(new ContractOrder("R_100", ContractType.Over, 2, 1, 1.00m), CancellationToken.None);

        Server.ServerSends(Proposal(await Sent("\"contract_type\":\"DIGITOVER\""), askPrice: "1", payout: "1.36"));

        Assert.Equal(new PriceQuote(1.00m, 1.36m, null), await quoting);
        Assert.DoesNotContain(Server.Sent, m => m.Contains("\"buy\":", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_refused_price_carries_Derivs_reason()
    {
        var quoting = _connection.QuoteAsync(new ContractOrder("R_100", ContractType.Under, 0, 1, 1.00m), CancellationToken.None);

        Server.ServerSends(Error(await Sent("\"proposal\":1"), "proposal", "ContractBuyValidationError", "Barrier is out of range."));

        var quote = await quoting;
        Assert.Null(quote.Payout);
        Assert.Equal("Barrier is out of range.", quote.Refusal);
    }

    [Fact]
    public async Task An_unknown_contract_type_is_rejected_without_asking_Deriv()
    {
        var outcome = await _connection.BuyAsync(Differs7 with { Type = (ContractType)99 }, CancellationToken.None);

        Assert.Equal(ContractResult.Rejected, outcome.Result);
        Assert.DoesNotContain(Server.Sent, m => m.Contains("\"proposal\":1", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("proposal")]
    [InlineData("buy")]
    public async Task A_refusal_by_Deriv_is_a_rejected_outcome_and_the_connection_stays(string refusedStep)
    {
        var buying = _connection.BuyAsync(Differs7, CancellationToken.None);
        var proposal = await Sent("\"proposal\":1");
        if (refusedStep == "proposal")
        {
            Server.ServerSends(Error(proposal, "proposal", "ContractBuyValidationError", "Minimum stake is 0.35."));
        }
        else
        {
            Server.ServerSends(Proposal(proposal));
            Server.ServerSends(Error(await Sent("\"buy\":"), "buy", "InsufficientBalance", "Your balance is too low."));
        }

        var outcome = await buying;
        Assert.Equal(ContractResult.Rejected, outcome.Result);
        Assert.Equal(0m, outcome.Profit);
        Assert.Null(outcome.ContractId);
        Assert.NotNull(outcome.Reason);
        Assert.Single(_transports.Created);   // same connection
    }

    [Fact]
    public async Task A_bought_Contract_is_followed_again_after_a_reconnect()
    {
        var buying = _connection.BuyAsync(Differs7, CancellationToken.None);
        Server.ServerSends(Proposal(await Sent("\"proposal\":1")));
        Server.ServerSends(Bought(await Sent("\"buy\":")));
        await Sent("\"proposal_open_contract\":1");

        Server.ServerCloses();
        await Eventually.True(() => TryAdvance(TimeSpan.FromSeconds(1)) && _transports.Created.Count == 2, "it reconnects");
        var second = _transports.Latest;
        await Sent("\"contract_id\":555", second);
        second.ServerSends(Open(null, 555, "won", 1, "0.09", "1.09"));

        Assert.Equal(ContractResult.Won, (await buying).Result);
    }

    [Fact]
    public async Task Closing_the_connection_waits_for_a_bought_Contract_to_settle()
    {
        var buying = _connection.BuyAsync(Differs7, CancellationToken.None);
        Server.ServerSends(Proposal(await Sent("\"proposal\":1")));
        Server.ServerSends(Bought(await Sent("\"buy\":")));
        await Sent("\"proposal_open_contract\":1");

        var closing = _connection.DisposeAsync().AsTask();
        await Eventually.Settle();
        Assert.False(closing.IsCompleted);
        Server.ServerSends(Open(null, 555, "lost", 1, "-1.00", "0.00"));

        Assert.Equal(ContractResult.Lost, (await buying).Result);
        await closing;
    }

    [Fact]
    public async Task A_result_that_never_arrives_ends_as_unknown_instead_of_waiting_forever()
    {
        var buying = _connection.BuyAsync(Differs7, CancellationToken.None);
        Server.ServerSends(Proposal(await Sent("\"proposal\":1")));
        Server.ServerSends(Bought(await Sent("\"buy\":")));
        var follow = await Sent("\"proposal_open_contract\":1");
        Server.ServerSends(Error(follow, "proposal_open_contract", "InvalidContractId", "Contract not found."));

        await Eventually.True(() => TryAdvance(TimeSpan.FromSeconds(10)) && buying.IsCompleted, "the wait ends");

        var outcome = await buying;
        Assert.Equal(ContractResult.Unknown, outcome.Result);
        Assert.Equal(555, outcome.ContractId);
        Assert.Contains("statement", outcome.Reason);
    }

    private bool TryAdvance(TimeSpan by)
    {
        _time.Advance(by);
        return true;
    }

    [GeneratedRegex("\"req_id\":(\\d+)")]
    private static partial Regex ReqId();

    private sealed class NoBrowser : IExternalBrowser
    {
        public void Open(Uri uri) => throw new InvalidOperationException("No browser in these tests.");
    }
}
