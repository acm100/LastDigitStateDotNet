using System.Globalization;
using System.Text.Json;
using LastDigit.Core;

namespace LastDigit.Tests.Core;

/// <summary>
/// The model's features (Model Strategy ticket 05): the committed, hand-checked test vectors in
/// research/feature-test-vectors.json, which the digit study reproduces too, reproduced exactly.
/// </summary>
public class ModelFeaturesTests
{
    private static readonly JsonElement Vectors =
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "feature-test-vectors.json"))).RootElement;

    public static TheoryData<string> Cases()
    {
        var names = new TheoryData<string>();
        foreach (var testCase in Vectors.GetProperty("cases").EnumerateArray())
            names.Add(testCase.GetProperty("name").GetString()!);
        return names;
    }

    private static JsonElement Case(string name) =>
        Vectors.GetProperty("cases").EnumerateArray().Single(c => c.GetProperty("name").GetString() == name);

    private static Symbol SymbolWith(PipSize pipSize) => new("R_100", "Volatility 100 Index", pipSize);

    private static (List<Tick> Ticks, int Newest, PipSize PipSize) TicksOf(JsonElement testCase)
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

    [Fact]
    public void The_feature_version_and_layout_are_the_test_vectors()
    {
        Assert.Equal(Vectors.GetProperty("feature_version").GetInt32(), ModelFeatures.Version);
        var layout = Vectors.GetProperty("layout").EnumerateArray()
            .Select(g => (g[0].GetString()!, g[1].GetInt32())).ToList();
        Assert.Equal(layout, ModelFeatures.Layout);
        Assert.Equal(layout.Sum(g => g.Item2), ModelFeatures.Size);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_features_reproduce_each_test_vector_exactly(string name)
    {
        var testCase = Case(name);
        var (ticks, newest, pipSize) = TicksOf(testCase);

        var values = ModelFeatures.Compute(ticks, newest, pipSize);

        var expected = Vectors.GetProperty("layout").EnumerateArray()
            .SelectMany(g => testCase.GetProperty("expected").GetProperty(g[0].GetString()!).EnumerateArray())
            .Select(v => v.GetInt32()).ToArray();
        Assert.Equal(expected, values);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void No_feature_reads_a_Tick_after_the_newest(string name)
    {
        var (ticks, newest, pipSize) = TicksOf(Case(name));
        var symbol = SymbolWith(pipSize);
        var laterChanged = ticks.Take(newest + 1).Concat([
            Tick.Create(symbol, DateTimeOffset.FromUnixTimeSeconds(1_900_000_000), 999.99m),
            Tick.Create(symbol, DateTimeOffset.FromUnixTimeSeconds(1_900_000_001), 0.01m),
        ]).ToList();

        Assert.Equal(ModelFeatures.Compute(ticks, newest, pipSize), ModelFeatures.Compute(laterChanged, newest, pipSize));
    }
}
