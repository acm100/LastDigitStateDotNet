using System.Text;
using System.Text.Json;
using LastDigit.Core;

namespace LastDigit.Deriv.Protocol;

/// <summary>
/// Builds the JSON requests the feed sends. Written with <see cref="Utf8JsonWriter"/> (no reflection),
/// so it also works in trimmed / AOT builds.
/// </summary>
public static class DerivRequests
{
    /// <summary>Deriv's contract_type for a digit <see cref="ContractType"/>; null for one it doesn't know (never guessed).</summary>
    public static string? ToDerivContractType(ContractType type) => type switch
    {
        ContractType.Differs => "DIGITDIFF",
        ContractType.Matches => "DIGITMATCH",
        ContractType.Over => "DIGITOVER",
        ContractType.Under => "DIGITUNDER",
        _ => null,
    };

    public static string ActiveSymbols(int reqId) => Write(w =>
    {
        w.WriteString("active_symbols", "brief");
        w.WriteNumber("req_id", reqId);
    });

    /// <summary>Recent history plus a live subscription to new ticks.</summary>
    public static string TicksHistoryAndSubscribe(string symbolCode, int count, int reqId) => Write(w =>
    {
        w.WriteString("ticks_history", symbolCode);
        w.WriteString("end", "latest");
        w.WriteNumber("count", count);
        w.WriteString("style", "ticks");
        w.WriteNumber("subscribe", 1);
        w.WriteNumber("req_id", reqId);
    });

    /// <summary>Past ticks with quote times from <paramref name="start"/> to <paramref name="end"/> (Unix seconds); no subscription.
    /// Deriv returns the newest <paramref name="count"/> of them.</summary>
    public static string TicksHistoryRange(string symbolCode, long start, long end, int count, int reqId) => Write(w =>
    {
        w.WriteString("ticks_history", symbolCode);
        w.WriteNumber("start", start);
        w.WriteNumber("end", end);
        w.WriteNumber("count", count);
        w.WriteString("style", "ticks");
        w.WriteNumber("req_id", reqId);
    });

    public static string ForgetAllTicks(int reqId) => Write(w =>
    {
        w.WriteString("forget_all", "ticks");
        w.WriteNumber("req_id", reqId);
    });

    /// <summary>The Active Account's balance, then a message on every change.</summary>
    public static string BalanceAndSubscribe(int reqId) => Write(w =>
    {
        w.WriteNumber("balance", 1);
        w.WriteNumber("subscribe", 1);
        w.WriteNumber("req_id", reqId);
    });

    /// <summary>A one-off price for a digit Contract (Deriv does not stream digit proposals for the Volatility indices).</summary>
    public static string DigitProposal(string symbolCode, string contractType, int digit, int duration, decimal stake, string currency,
        int reqId) => Write(w =>
    {
        w.WriteNumber("proposal", 1);
        w.WriteString("contract_type", contractType);
        w.WriteString("barrier", digit.ToString(System.Globalization.CultureInfo.InvariantCulture));
        w.WriteNumber("duration", duration);
        w.WriteString("duration_unit", "t");
        w.WriteString("basis", "stake");
        w.WriteNumber("amount", stake);
        w.WriteString("currency", currency);
        w.WriteString("underlying_symbol", symbolCode);
        w.WriteNumber("req_id", reqId);
    });

    /// <summary>Buys a priced proposal; a proposal id can't be bought twice, unlike a buy with parameters.</summary>
    public static string Buy(string proposalId, decimal maxPrice, int reqId) => Write(w =>
    {
        w.WriteString("buy", proposalId);
        w.WriteNumber("price", maxPrice);
        w.WriteNumber("req_id", reqId);
    });

    /// <summary>Updates of a bought Contract until it settles.</summary>
    public static string OpenContractAndSubscribe(long contractId, int reqId) => Write(w =>
    {
        w.WriteNumber("proposal_open_contract", 1);
        w.WriteNumber("contract_id", contractId);
        w.WriteNumber("subscribe", 1);
        w.WriteNumber("req_id", reqId);
    });

    public static string Forget(string subscriptionId, int reqId) => Write(w =>
    {
        w.WriteString("forget", subscriptionId);
        w.WriteNumber("req_id", reqId);
    });

    public static string Ping(int reqId) => Write(w =>
    {
        w.WriteNumber("ping", 1);
        w.WriteNumber("req_id", reqId);
    });

    private static string Write(Action<Utf8JsonWriter> body)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            body(writer);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }
}
