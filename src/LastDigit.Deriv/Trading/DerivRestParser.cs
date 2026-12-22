using System.Globalization;
using System.Text.Json;
using LastDigit.Core;

namespace LastDigit.Deriv.Trading;

/// <summary>
/// Reads Deriv's REST answers for Login and Trade Mode. The docs leave the account object's field names open
/// (checked 2026-12-22), so the account parser accepts the likely spellings, and treats an account whose kind it can't
/// tell as <see cref="AccountKind.Real"/>: the side that is marked red and must be confirmed.
/// </summary>
public static class DerivRestParser
{
    /// <summary>The token endpoint's answer: <c>{"access_token": "…", "expires_in": 2592000, "token_type": "Bearer"}</c>.</summary>
    public static (string AccessToken, TimeSpan? ExpiresIn) ParseToken(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var token = root.GetProperty("access_token").GetString();
        if (string.IsNullOrWhiteSpace(token))
            throw new FormatException("Deriv's token answer has no access token.");
        TimeSpan? expiresIn = root.TryGetProperty("expires_in", out var e) && e.ValueKind == JsonValueKind.Number
            ? TimeSpan.FromSeconds(e.GetDouble())
            : null;
        return (token, expiresIn);
    }

    /// <summary>The account list: <c>{"data": [ … ]}</c>, or a bare array.</summary>
    /// <param name="fieldNames">The first account's field names (no values), to confirm the shape in the log.</param>
    public static IReadOnlyList<Account> ParseAccounts(string json, out IReadOnlyList<string> fieldNames)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var list = root.ValueKind == JsonValueKind.Array ? root : root.GetProperty("data");
        var accounts = new List<Account>();
        fieldNames = [];
        foreach (var item in list.EnumerateArray())
        {
            if (accounts.Count == 0)
                fieldNames = [.. item.EnumerateObject().Select(p => p.Name)];
            var id = ReadString(item, "account_id", "id", "loginid", "login_id");
            if (string.IsNullOrEmpty(id))
                continue;
            accounts.Add(new Account(
                id,
                KindOf(item, id),
                ReadString(item, "currency") ?? "",
                ReadDecimal(item, "balance")));
        }
        return accounts;
    }

    /// <summary>The one-time password answer: <c>{"data": {"url": "wss://…?otp=…"}}</c>.</summary>
    public static Uri ParseOtpUrl(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var holder = root.TryGetProperty("data", out var data) ? data : root;
        var url = ReadString(holder, "url") ?? throw new FormatException("Deriv's one-time password answer has no url.");
        return new Uri(url);
    }

    /// <summary>The human-readable message of an error body, whatever its shape; null if none.</summary>
    public static string? ParseErrorMessage(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return FindMessage(doc.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? FindMessage(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var name in new[] { "message", "error_description" })
                {
                    if (e.TryGetProperty(name, out var m) && m.ValueKind == JsonValueKind.String)
                        return m.GetString();
                }
                foreach (var p in e.EnumerateObject())
                {
                    if (FindMessage(p.Value) is { } inner)
                        return inner;
                }
                return null;
            case JsonValueKind.Array:
                foreach (var item in e.EnumerateArray())
                {
                    if (FindMessage(item) is { } inner)
                        return inner;
                }
                return null;
            default:
                return null;
        }
    }

    private static AccountKind KindOf(JsonElement item, string id)
    {
        var type = ReadString(item, "account_type", "type", "category");
        if (type is not null)
        {
            if (type.Contains("demo", StringComparison.OrdinalIgnoreCase) || type.Contains("virtual", StringComparison.OrdinalIgnoreCase))
                return AccountKind.Demo;
            if (type.Contains("real", StringComparison.OrdinalIgnoreCase))
                return AccountKind.Real;
        }
        foreach (var flag in new[] { "is_virtual", "is_demo" })
        {
            if (item.TryGetProperty(flag, out var f))
            {
                if (f.ValueKind is JsonValueKind.True || f.ValueKind == JsonValueKind.Number && f.GetDouble() != 0)
                    return AccountKind.Demo;
                if (f.ValueKind is JsonValueKind.False || f.ValueKind == JsonValueKind.Number)
                    return AccountKind.Real;
            }
        }
        return id.StartsWith("VR", StringComparison.OrdinalIgnoreCase) || id.StartsWith("DEM", StringComparison.OrdinalIgnoreCase)
            ? AccountKind.Demo
            : AccountKind.Real;
    }

    private static string? ReadString(JsonElement item, params string[] names)
    {
        foreach (var name in names)
        {
            if (!item.TryGetProperty(name, out var v))
                continue;
            if (v.ValueKind == JsonValueKind.String)
                return v.GetString();
            if (v.ValueKind == JsonValueKind.Number)
                return v.GetRawText();
        }
        return null;
    }

    private static decimal? ReadDecimal(JsonElement item, string name)
    {
        if (!item.TryGetProperty(name, out var v))
            return null;
        return v.ValueKind switch
        {
            JsonValueKind.Number => v.GetDecimal(),
            JsonValueKind.String when decimal.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => d,
            _ => null,
        };
    }
}
