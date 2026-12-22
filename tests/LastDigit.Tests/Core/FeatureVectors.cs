using System.Globalization;
using System.Text.Json;
using LastDigit.Core;

namespace LastDigit.Tests.Core;

/// <summary>The committed feature test vectors (research/feature-test-vectors.json), shared with the digit study.</summary>
internal static class FeatureVectors
{
    public static readonly JsonElement Root =
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "feature-test-vectors.json"))).RootElement;

    public static IEnumerable<JsonElement> All => Root.GetProperty("cases").EnumerateArray();

    public static string NameOf(JsonElement testCase) => testCase.GetProperty("name").GetString()!;

    public static JsonElement Case(string name) => All.Single(c => NameOf(c) == name);

    public static Symbol SymbolWith(PipSize pipSize) => new("R_100", "Volatility 100 Index", pipSize);

    /// <summary>The case's Ticks, one a second, and which of them is the newest.</summary>
    public static (List<Tick> Ticks, int Newest, PipSize PipSize) TicksOf(JsonElement testCase)
    {
        var pipSize = new PipSize(testCase.GetProperty("pip_size").GetInt32());
        var symbol = SymbolWith(pipSize);
        var ticks = new List<Tick>();
        foreach (var segment in testCase.GetProperty("segments").EnumerateArray())
        {
            for (var i = 0; i < segment.GetProperty("times").GetInt32(); i++)
            {
                foreach (var quote in segment.GetProperty("quotes").EnumerateArray())
                {
                    ticks.Add(Tick.Create(symbol, DateTimeOffset.FromUnixTimeSeconds(1_766_400_000 + ticks.Count),
                        decimal.Parse(quote.GetString()!, CultureInfo.InvariantCulture)));
                }
            }
        }
        var newest = testCase.TryGetProperty("newest", out var n) ? n.GetInt32() : ticks.Count - 1;
        return (ticks, newest, pipSize);
    }
}
