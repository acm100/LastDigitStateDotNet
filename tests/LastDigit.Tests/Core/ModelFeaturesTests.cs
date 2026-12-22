using System.Text.Json;
using LastDigit.Core;

namespace LastDigit.Tests.Core;

/// <summary>
/// The model's features (Model Strategy ticket 05): the committed, hand-checked test vectors in
/// research/feature-test-vectors.json, which the digit study reproduces too, reproduced exactly.
/// </summary>
public class ModelFeaturesTests
{
    public static TheoryData<string> Cases()
    {
        var names = new TheoryData<string>();
        foreach (var testCase in FeatureVectors.All)
            names.Add(FeatureVectors.NameOf(testCase));
        return names;
    }

    [Fact]
    public void The_feature_version_and_layout_are_the_test_vectors()
    {
        Assert.Equal(ModelFeatures.Version, FeatureVectors.Root.GetProperty("feature_version").GetInt32());
        var layout = FeatureVectors.Root.GetProperty("layout").EnumerateArray()
            .Select(g => (g[0].GetString()!, g[1].GetInt32())).ToList();
        Assert.Equal(layout, ModelFeatures.Layout);
        Assert.Equal(layout.Sum(g => g.Item2), ModelFeatures.Size);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_features_reproduce_each_test_vector_exactly(string name)
    {
        var testCase = FeatureVectors.Case(name);
        var (ticks, newest, pipSize) = FeatureVectors.TicksOf(testCase);

        var values = ModelFeatures.Compute(ticks, newest, pipSize);

        var expected = FeatureVectors.Root.GetProperty("layout").EnumerateArray()
            .SelectMany(g => testCase.GetProperty("expected").GetProperty(g[0].GetString()!).EnumerateArray())
            .Select(v => v.GetInt32()).ToArray();
        Assert.Equal(expected, values);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void No_feature_reads_a_Tick_after_the_newest(string name)
    {
        var (ticks, newest, pipSize) = FeatureVectors.TicksOf(FeatureVectors.Case(name));
        var symbol = FeatureVectors.SymbolWith(pipSize);
        var laterChanged = ticks.Take(newest + 1).Concat([
            Tick.Create(symbol, DateTimeOffset.FromUnixTimeSeconds(1_900_000_000), 999.99m),
            Tick.Create(symbol, DateTimeOffset.FromUnixTimeSeconds(1_900_000_001), 0.01m),
        ]).ToList();

        Assert.Equal(ModelFeatures.Compute(ticks, newest, pipSize), ModelFeatures.Compute(laterChanged, newest, pipSize));
    }
}
