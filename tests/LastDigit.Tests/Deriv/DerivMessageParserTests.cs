using LastDigit.Deriv.Protocol;

namespace LastDigit.Tests.Deriv;

public class DerivMessageParserTests
{
    [Fact]
    public void History_keeps_exact_prices_including_trailing_zeros()
    {
        var json = DerivJson.History("R_100", "sub-1", "2.0", (1797073790, "486.24"), (1797073792, "486.20"));

        var history = Assert.IsType<HistoryMessage>(DerivMessageParser.Parse(json));

        Assert.Equal("R_100", history.SymbolCode);
        Assert.Equal(2, history.PipDecimals);
        Assert.Equal("sub-1", history.SubscriptionId);
        Assert.Equal([new HistoryPoint(1797073790, 486.24m), new HistoryPoint(1797073792, 486.20m)], history.Points);
    }

    [Fact]
    public void Tick_is_parsed_with_its_subscription_and_pip_size()
    {
        var tick = Assert.IsType<TickMessage>(DerivMessageParser.Parse(DerivJson.Tick("R_100", "sub-1", 1797075790, "478.80")));

        Assert.Equal("R_100", tick.SymbolCode);
        Assert.Equal(1797075790, tick.Epoch);
        Assert.Equal(478.80m, tick.Quote);
        Assert.Equal(2, tick.PipDecimals);
        Assert.Equal("sub-1", tick.SubscriptionId);
    }

    [Fact]
    public void Active_symbols_use_the_new_api_field_names()
    {
        var list = Assert.IsType<ActiveSymbolsMessage>(DerivMessageParser.Parse(DerivJson.ActiveSymbols));

        var r10 = Assert.Single(list.Symbols, s => s.Code == "R_10");
        Assert.Equal("Volatility 10 Index", r10.Name);
        Assert.Equal("synthetic_index", r10.Market);
        Assert.Equal("random_index", r10.Submarket);
        Assert.Equal(0.001m, r10.PipValue);
        Assert.Equal(1, list.ReqId);
    }

    [Fact]
    public void Errors_carry_the_request_type_and_code()
    {
        var error = Assert.IsType<ErrorMessage>(DerivMessageParser.Parse(DerivJson.TicksHistoryError("InvalidSymbol")));

        Assert.Equal("ticks_history", error.RequestType);
        Assert.Equal("InvalidSymbol", error.Code);
        Assert.Equal(5, error.ReqId);
    }

    [Fact]
    public void Pong_and_unknown_messages_are_recognised()
    {
        Assert.IsType<PongMessage>(DerivMessageParser.Parse(DerivJson.Pong));
        Assert.Equal("website_status", Assert.IsType<UnknownMessage>(DerivMessageParser.Parse("""{"msg_type":"website_status"}""")).MsgType);
    }

    [Fact]
    public void Malformed_json_is_a_format_exception()
    {
        Assert.Throws<FormatException>(() => DerivMessageParser.Parse("{not json"));
        Assert.Throws<FormatException>(() => DerivMessageParser.Parse("""{"msg_type":"tick"}"""));
    }

    [Fact]
    public void Requests_are_the_documented_shape()
    {
        Assert.Equal(
            """{"ticks_history":"R_100","end":"latest","count":1000,"style":"ticks","subscribe":1,"req_id":7}""",
            DerivRequests.TicksHistoryAndSubscribe("R_100", 1000, 7));
        Assert.Equal("""{"forget_all":"ticks","req_id":8}""", DerivRequests.ForgetAllTicks(8));
        Assert.Equal("""{"ping":1,"req_id":9}""", DerivRequests.Ping(9));
        Assert.Equal("""{"active_symbols":"brief","req_id":1}""", DerivRequests.ActiveSymbols(1));
    }
}
