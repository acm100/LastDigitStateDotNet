using System.Globalization;

namespace LastDigit.Presentation;

/// <summary>How the bar writes values into its CSV files: invariant culture, RFC 4180 quoting.</summary>
internal static class CsvText
{
    /// <summary>An amount of money with at least 2 and at most 4 decimals, e.g. 1.00 or 1.3612.</summary>
    public static string Money(decimal value) => value.ToString("0.00##", CultureInfo.InvariantCulture);

    /// <summary>A text field, in quotes (doubled inside) only when it holds a comma, a quote or a line break.</summary>
    public static string Field(string value) =>
        value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
}
