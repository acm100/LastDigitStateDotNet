using System.Globalization;
using System.Text.Json;

namespace LastDigit.Deriv.Protocol;

/// <summary>
/// Turns Deriv's JSON into <see cref="DerivMessage"/>s. The only code that knows Deriv's field names (docs/adr/0002).
/// Prices are read from the JSON text as decimals, so trailing zeros and exact values are preserved.
/// </summary>
public static class DerivMessageParser
{
    /// <exception cref="FormatException">The text is not a Deriv message this parser understands.</exception>
    public static DerivMessage Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return Parse(doc.RootElement);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new FormatException("Unrecognised Deriv message.", ex);
        }
    }

    private static DerivMessage Parse(JsonElement root)
    {
        var reqId = root.TryGetProperty("req_id", out var r) && r.ValueKind == JsonValueKind.Number ? r.GetInt32() : (int?)null;
        var msgType = root.TryGetProperty("msg_type", out var mt) ? mt.GetString() ?? "" : "";

        if (root.TryGetProperty("error", out var error))
        {
            return new ErrorMessage(
                reqId,
                msgType,
                error.TryGetProperty("code", out var c) ? c.GetString() ?? "" : "",
                error.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "");
        }

        return msgType switch
        {
            "active_symbols" => ParseActiveSymbols(root, reqId),
            "history" => ParseHistory(root, reqId),
            "tick" => ParseTick(root, reqId),
            "balance" => ParseBalance(root, reqId),
            "proposal" => ParseProposal(root, reqId),
            "buy" => ParseBuy(root, reqId),
            "proposal_open_contract" => ParseOpenContract(root, reqId),
            "ping" => new PongMessage(reqId),
            "forget_all" => new ForgetAllMessage(reqId),
            _ => new UnknownMessage(reqId, msgType),
        };
    }

    private static ActiveSymbolsMessage ParseActiveSymbols(JsonElement root, int? reqId)
    {
        var symbols = new List<DerivSymbolInfo>();
        foreach (var s in root.GetProperty("active_symbols").EnumerateArray())
        {
            symbols.Add(new DerivSymbolInfo(
                Code: s.GetProperty("underlying_symbol").GetString()!,
                Name: s.GetProperty("underlying_symbol_name").GetString()!,
                Market: s.GetProperty("market").GetString()!,
                Submarket: s.GetProperty("submarket").GetString()!,
                PipValue: s.GetProperty("pip_size").GetDecimal()));
        }
        return new ActiveSymbolsMessage(reqId, symbols);
    }

    private static HistoryMessage ParseHistory(JsonElement root, int? reqId)
    {
        var history = root.GetProperty("history");
        var prices = history.GetProperty("prices");
        var times = history.GetProperty("times");
        if (prices.GetArrayLength() != times.GetArrayLength())
            throw new InvalidOperationException("History prices and times differ in length.");

        var points = new HistoryPoint[prices.GetArrayLength()];
        var i = 0;
        using (var p = prices.EnumerateArray())
        using (var t = times.EnumerateArray())
        {
            while (p.MoveNext() && t.MoveNext())
                points[i++] = new HistoryPoint(t.Current.GetInt64(), ReadPrice(p.Current));
        }

        return new HistoryMessage(
            reqId,
            SymbolCode: root.GetProperty("echo_req").GetProperty("ticks_history").GetString()!,
            PipDecimals: ReadPipDecimals(root),
            Points: points,
            SubscriptionId: ReadSubscriptionId(root));
    }

    private static TickMessage ParseTick(JsonElement root, int? reqId)
    {
        var tick = root.GetProperty("tick");
        return new TickMessage(
            reqId,
            SymbolCode: tick.GetProperty("symbol").GetString()!,
            Epoch: tick.GetProperty("epoch").GetInt64(),
            Quote: ReadPrice(tick.GetProperty("quote")),
            PipDecimals: ReadPipDecimals(tick),
            SubscriptionId: ReadSubscriptionId(root) ?? (tick.TryGetProperty("id", out var id) ? id.GetString() : null));
    }

    private static ProposalMessage ParseProposal(JsonElement root, int? reqId)
    {
        var p = root.GetProperty("proposal");
        return new ProposalMessage(reqId, p.GetProperty("id").GetString()!, ReadPrice(p.GetProperty("ask_price")),
            ReadPrice(p.GetProperty("payout")));
    }

    private static BuyMessage ParseBuy(JsonElement root, int? reqId)
    {
        var b = root.GetProperty("buy");
        return new BuyMessage(reqId, b.GetProperty("contract_id").GetInt64(), ReadPrice(b.GetProperty("buy_price")),
            ReadPrice(b.GetProperty("payout")), b.TryGetProperty("purchase_time", out var t) ? t.GetInt64() : 0);
    }

    /// <summary>Amounts arrive as strings here (schema checked 2026-12-22), flags as 0/1.</summary>
    private static OpenContractMessage ParseOpenContract(JsonElement root, int? reqId)
    {
        var c = root.GetProperty("proposal_open_contract");
        decimal? Amount(string name) =>
            c.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.Number or JsonValueKind.String ? ReadPrice(v) : null;
        var isSold = c.TryGetProperty("is_sold", out var sold) && sold.ValueKind switch
        {
            JsonValueKind.Number => sold.GetInt32() != 0,
            JsonValueKind.True => true,
            _ => false,
        };
        return new OpenContractMessage(
            reqId,
            c.GetProperty("contract_id").GetInt64(),
            isSold,
            c.TryGetProperty("status", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null,
            Amount("buy_price"),
            Amount("profit"),
            Amount("sell_price"),
            c.TryGetProperty("sell_time", out var st) && st.ValueKind == JsonValueKind.Number ? st.GetInt64() : null,
            ReadSubscriptionId(root));
    }

    /// <summary>
    /// <c>{"balance": {"balance": 123.45, "currency": "USD"}}</c>; the docs do not show the options endpoint's exact
    /// shape yet, so a bare number under <c>balance</c> is accepted too.
    /// </summary>
    private static BalanceMessage ParseBalance(JsonElement root, int? reqId)
    {
        var balance = root.GetProperty("balance");
        if (balance.ValueKind == JsonValueKind.Object)
        {
            return new BalanceMessage(reqId, ReadPrice(balance.GetProperty("balance")),
                balance.TryGetProperty("currency", out var c) ? c.GetString() : null);
        }
        return new BalanceMessage(reqId, ReadPrice(balance), null);
    }

    /// <summary>Prices normally arrive as JSON numbers, but accept numeric strings too.</summary>
    private static decimal ReadPrice(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Number => e.GetDecimal(),
        JsonValueKind.String => decimal.Parse(e.GetString()!, NumberStyles.Float, CultureInfo.InvariantCulture),
        _ => throw new InvalidOperationException($"Unexpected price value: {e.GetRawText()}"),
    };

    /// <summary><c>pip_size</c> as a decimal-places count: history sends 2.0, ticks send 2.</summary>
    private static int? ReadPipDecimals(JsonElement owner) =>
        owner.TryGetProperty("pip_size", out var pip) && pip.ValueKind == JsonValueKind.Number
            ? (int)Math.Round(pip.GetDecimal())
            : null;

    private static string? ReadSubscriptionId(JsonElement root) =>
        root.TryGetProperty("subscription", out var sub) && sub.TryGetProperty("id", out var id) ? id.GetString() : null;
}
