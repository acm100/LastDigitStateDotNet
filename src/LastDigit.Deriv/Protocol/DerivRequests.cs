using System.Text;
using System.Text.Json;

namespace LastDigit.Deriv.Protocol;

/// <summary>
/// Builds the JSON requests the feed sends. Written with <see cref="Utf8JsonWriter"/> (no reflection),
/// so it also works in trimmed / AOT builds.
/// </summary>
public static class DerivRequests
{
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
