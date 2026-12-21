namespace LastDigit.Tests.Deriv;

/// <summary>Deriv messages, shaped exactly like those captured from the live public endpoint on 2026-12-12.</summary>
internal static class DerivJson
{
    public static string History(string symbol, string subscriptionId, string pipSize, params (long Epoch, string Price)[] points) =>
        $$$"""
        {"echo_req":{"ticks_history":"{{{symbol}}}","end":"latest","count":1000,"style":"ticks","subscribe":1,"req_id":2},
         "history":{"prices":[{{{string.Join(",", points.Select(p => p.Price))}}}],"times":[{{{string.Join(",", points.Select(p => p.Epoch))}}}]},
         "msg_type":"history","pip_size":{{{pipSize}}},"req_id":2,"subscription":{"id":"{{{subscriptionId}}}"}}
        """;

    /// <summary>Answer to a ranged <c>ticks_history</c> (no subscription).</summary>
    public static string HistoryRange(string symbol, int reqId, string pipSize, params (long Epoch, string Price)[] points) =>
        $$$"""
        {"echo_req":{"ticks_history":"{{{symbol}}}","start":0,"end":0,"count":2000,"style":"ticks","req_id":{{{reqId}}}},
         "history":{"prices":[{{{string.Join(",", points.Select(p => p.Price))}}}],"times":[{{{string.Join(",", points.Select(p => p.Epoch))}}}]},
         "msg_type":"history","pip_size":{{{pipSize}}},"req_id":{{{reqId}}}}
        """;

    public static string Tick(string symbol, string subscriptionId, long epoch, string quote, int pipSize = 2) =>
        $$$"""
        {"echo_req":{"ticks_history":"{{{symbol}}}","subscribe":1,"req_id":2},"msg_type":"tick","req_id":2,
         "subscription":{"id":"{{{subscriptionId}}}"},
         "tick":{"ask":0,"bid":0,"epoch":{{{epoch}}},"id":"{{{subscriptionId}}}","pip_size":{{{pipSize}}},"quote":{{{quote}}},"symbol":"{{{symbol}}}"}}
        """;

    public const string ForgetAll = """{"echo_req":{"forget_all":"ticks","req_id":3},"forget_all":["sub-1"],"msg_type":"forget_all","req_id":3}""";

    public const string Pong ="""{"echo_req":{"ping":1,"req_id":4},"msg_type":"ping","ping":"pong","req_id":4}""";

    public static string TicksHistoryError(string code) =>
        $$$"""
        {"echo_req":{"ticks_history":"NOPE","req_id":5},"error":{"code":"{{{code}}}","message":"Invalid symbol \"NOPE\"."},"msg_type":"ticks_history","req_id":5}
        """;

    public const string ActiveSymbols = """
        {"active_symbols":[
          {"exchange_is_open":1,"is_trading_suspended":0,"market":"synthetic_index","pip_size":0.01,"subgroup":"synthetics","submarket":"random_index","trade_count":1,"underlying_symbol":"1HZ100V","underlying_symbol_name":"Volatility 100 (1s) Index"},
          {"exchange_is_open":1,"is_trading_suspended":0,"market":"synthetic_index","pip_size":0.01,"subgroup":"synthetics","submarket":"random_index","trade_count":1,"underlying_symbol":"1HZ10V","underlying_symbol_name":"Volatility 10 (1s) Index"},
          {"exchange_is_open":1,"is_trading_suspended":0,"market":"synthetic_index","pip_size":0.01,"subgroup":"synthetics","submarket":"random_index","trade_count":1,"underlying_symbol":"R_100","underlying_symbol_name":"Volatility 100 Index"},
          {"exchange_is_open":1,"is_trading_suspended":0,"market":"synthetic_index","pip_size":0.001,"subgroup":"synthetics","submarket":"random_index","trade_count":1,"underlying_symbol":"R_10","underlying_symbol_name":"Volatility 10 Index"},
          {"exchange_is_open":1,"is_trading_suspended":0,"market":"synthetic_index","pip_size":0.0001,"subgroup":"synthetics","submarket":"random_index","trade_count":1,"underlying_symbol":"R_50","underlying_symbol_name":"Volatility 50 Index"},
          {"exchange_is_open":1,"is_trading_suspended":0,"market":"synthetic_index","pip_size":0.01,"subgroup":"synthetics","submarket":"crash_index","trade_count":1,"underlying_symbol":"CRASH500","underlying_symbol_name":"Crash 500 Index"},
          {"exchange_is_open":1,"is_trading_suspended":0,"market":"forex","pip_size":0.00001,"subgroup":"none","submarket":"major_pairs","trade_count":1,"underlying_symbol":"frxEURUSD","underlying_symbol_name":"EUR/USD"}
        ],"echo_req":{"active_symbols":"brief","req_id":1},"msg_type":"active_symbols","req_id":1}
        """;
}
