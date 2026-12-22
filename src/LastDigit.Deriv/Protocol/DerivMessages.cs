namespace LastDigit.Deriv.Protocol;

/// <summary>A message received from Deriv, already parsed. Prices are exact decimals.</summary>
public abstract record DerivMessage(int? ReqId);

/// <summary>One entry of the <c>active_symbols</c> list.</summary>
/// <param name="PipValue">Smallest price step, e.g. 0.01.</param>
public sealed record DerivSymbolInfo(string Code, string Name, string Market, string Submarket, decimal PipValue);

public sealed record ActiveSymbolsMessage(int? ReqId, IReadOnlyList<DerivSymbolInfo> Symbols) : DerivMessage(ReqId);

/// <summary>One historical price.</summary>
public readonly record struct HistoryPoint(long Epoch, decimal Price);

/// <summary>Response to <c>ticks_history</c>.</summary>
/// <param name="SymbolCode">The requested symbol (from <c>echo_req</c>).</param>
/// <param name="PipDecimals">Decimal places of the symbol's quotes, if Deriv sent them.</param>
/// <param name="SubscriptionId">Id of the live tick stream that follows, if subscribed.</param>
public sealed record HistoryMessage(
    int? ReqId,
    string SymbolCode,
    int? PipDecimals,
    IReadOnlyList<HistoryPoint> Points,
    string? SubscriptionId) : DerivMessage(ReqId);

/// <summary>One live tick of a subscription.</summary>
public sealed record TickMessage(
    int? ReqId,
    string SymbolCode,
    long Epoch,
    decimal Quote,
    int? PipDecimals,
    string? SubscriptionId) : DerivMessage(ReqId);

/// <summary>The Active Account's balance, in reply to <c>balance</c> and on every change while subscribed.</summary>
public sealed record BalanceMessage(int? ReqId, decimal Balance, string? Currency) : DerivMessage(ReqId);

/// <summary>A price for a Contract; <see cref="Id"/> is what <c>buy</c> takes.</summary>
public sealed record ProposalMessage(int? ReqId, string Id, decimal AskPrice, decimal Payout) : DerivMessage(ReqId);

/// <summary>Receipt of a purchase.</summary>
public sealed record BuyMessage(int? ReqId, long ContractId, decimal BuyPrice, decimal Payout, long PurchaseTime) : DerivMessage(ReqId);

/// <summary>An update of a bought Contract; <see cref="IsSold"/> once it has settled.</summary>
/// <param name="Status">"open", "won", "lost", "sold", "cancelled", or null.</param>
/// <param name="SellPrice">What the Contract paid back, once sold.</param>
public sealed record OpenContractMessage(
    int? ReqId,
    long ContractId,
    bool IsSold,
    string? Status,
    decimal? BuyPrice,
    decimal? Profit,
    decimal? SellPrice,
    long? SellTime,
    string? SubscriptionId) : DerivMessage(ReqId);

public sealed record PongMessage(int? ReqId) : DerivMessage(ReqId);

public sealed record ForgetAllMessage(int? ReqId) : DerivMessage(ReqId);

/// <summary>An error reply to any request.</summary>
/// <param name="RequestType">The <c>msg_type</c> of the failed request, e.g. "ticks_history".</param>
public sealed record ErrorMessage(int? ReqId, string RequestType, string Code, string Message) : DerivMessage(ReqId);

/// <summary>Anything the feed does not use.</summary>
public sealed record UnknownMessage(int? ReqId, string MsgType) : DerivMessage(ReqId);
