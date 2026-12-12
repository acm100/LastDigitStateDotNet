namespace LastDigit.Deriv;

/// <summary>Deriv answered a request with an error.</summary>
public sealed class DerivApiException(string requestType, string code, string message)
    : Exception($"Deriv rejected {requestType}: {code} — {message}")
{
    public string RequestType { get; } = requestType;

    public string Code { get; } = code;
}
