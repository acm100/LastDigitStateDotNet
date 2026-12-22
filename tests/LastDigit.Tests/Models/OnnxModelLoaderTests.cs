using System.Text.Json;
using LastDigit.Core;
using LastDigit.Models;
using LastDigit.Tests.Core;
using Microsoft.Extensions.Logging;

namespace LastDigit.Tests.Models;

/// <summary>
/// The model loader with a tiny real ONNX file (docs/specs/model-strategy.md, seam 6). tiny-model.* are written by the
/// digit study (`digitstudy fixture`), with PyTorch's probabilities for each feature test vector.
/// </summary>
public sealed class OnnxModelLoaderTests : IDisposable
{
    private static readonly string Fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures");

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "lastdigit-models-" + Guid.NewGuid().ToString("N"));
    private readonly RecordingLog _log = new();
    private readonly List<IDigitModel> _loaded = [];

    public OnnxModelLoaderTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        foreach (var model in _loaded)
            model.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private void AddTinyModel(string stem = "R_100-1t-frequency")
    {
        File.Copy(Path.Combine(Fixtures, "tiny-model.onnx"), Path.Combine(_folder, stem + ".onnx"));
        File.Copy(Path.Combine(Fixtures, "tiny-model.json"), Path.Combine(_folder, stem + ".json"));
    }

    private IReadOnlyList<IDigitModel> Load()
    {
        var models = new OnnxModelLoader(_folder, _log).Load();
        _loaded.AddRange(models);
        return models;
    }

    [Fact]
    public void The_tiny_model_loads_and_gives_the_studys_probabilities_for_each_test_vector()
    {
        AddTinyModel();

        var model = Assert.Single(Load());

        var expected = JsonDocument.Parse(File.ReadAllText(Path.Combine(Fixtures, "tiny-model.expected.json"))).RootElement;
        foreach (var testCase in expected.GetProperty("cases").EnumerateArray())
        {
            var (ticks, newest, pipSize) = FeatureVectors.TicksOf(FeatureVectors.Case(testCase.GetProperty("name").GetString()!));
            var probabilities = model.Predict(ModelFeatures.Compute(ticks, newest, pipSize));

            var studys = testCase.GetProperty("probabilities").EnumerateArray().Select(p => p.GetDouble()).ToList();
            Assert.Equal(10, probabilities.Count);
            for (var digit = 0; digit < 10; digit++)
                Assert.Equal(studys[digit], probabilities[digit], 1e-5);
        }
    }

    [Fact]
    public void An_accepted_model_says_what_it_is_for_and_how_it_did_through_the_gate()
    {
        AddTinyModel();

        var description = Assert.Single(Load()).Description;

        // tiny-model.json: a frequency model for R_100 at Duration 1 that failed the gate, 9,000 of 10,000 won in each period
        Assert.Equal(("R_100", 1, "frequency", "Frequency counts"),
            (description.SymbolCode, description.Duration, description.Kind, description.Title));
        Assert.Equal(ModelFeatures.Version, description.FeatureVersion);
        Assert.False(description.Trusted);
        Assert.False(description.Gate.Passed);
        Assert.True(description.Gate.Judged);
        Assert.Equal("failed", description.Gate.Text);
        Assert.Equal(3, description.Gate.Periods.Count);
        Assert.All(description.Gate.Periods, period =>
            Assert.Equal(new GatePeriod(10_000, 9_000, 0.9, 0.917431, 1.0, false), period));
        Assert.Contains(_log.Entries, e => e.Level == LogLevel.Information && e.Message.Contains("R_100-1t-frequency"));
    }

    private void AddBrokenModel(string stem, Func<string, string> description, byte[]? onnx = null)
    {
        File.WriteAllBytes(Path.Combine(_folder, stem + ".onnx"),
            onnx ?? File.ReadAllBytes(Path.Combine(Fixtures, "tiny-model.onnx")));
        File.WriteAllText(Path.Combine(_folder, stem + ".json"),
            description(File.ReadAllText(Path.Combine(Fixtures, "tiny-model.json"))));
    }

    private void AssertRefusedOnly(string stem, string reason)
    {
        var model = Assert.Single(Load());   // the good one beside it still loads
        Assert.Equal(("R_100", 1), (model.Description.SymbolCode, model.Description.Duration));
        var refusal = Assert.Single(_log.Entries, e => e.Level == LogLevel.Warning);
        Assert.Contains(stem, refusal.Message);
        Assert.Contains(reason, refusal.Message);
        Assert.DoesNotContain(_folder, refusal.Message);   // the path names the user's folder: never logged
    }

    [Fact]
    public void A_model_whose_description_is_unreadable_is_refused_and_the_reason_logged()
    {
        AddTinyModel();
        AddBrokenModel("R_100-2t-frequency", json => json[..(json.Length / 2)]);

        AssertRefusedOnly("R_100-2t-frequency", "description");
    }

    [Theory]
    [InlineData("\"duration\": 1,", "\"duration\": 1.5,")]            // a number of another kind
    [InlineData("\"symbol\": \"R_100\",", "\"symbol\": null,")]       // a name that is missing
    [InlineData("\"gate\": {", "\"gate\": null, \"x\": {")]          // a part that is missing
    public void A_model_whose_description_has_a_wrong_value_is_refused_and_the_reason_logged(string value, string wrong)
    {
        AddTinyModel();
        AddBrokenModel("R_100-2t-frequency", json =>
        {
            Assert.Contains(value, json);
            return json.Replace(value, wrong);
        });

        AssertRefusedOnly("R_100-2t-frequency", "description");
    }

    [Fact]
    public void A_model_expecting_another_number_of_features_is_refused_and_the_reason_logged()
    {
        AddTinyModel();
        AddBrokenModel("R_100-2t-frequency", json => json.Replace("\"feature_size\": 175,", "\"feature_size\": 174,"));

        AssertRefusedOnly("R_100-2t-frequency", "174 features");
    }

    [Fact]
    public void A_model_trained_on_another_feature_version_is_refused_and_the_reason_logged()
    {
        AddTinyModel();
        AddBrokenModel("R_100-2t-frequency", json => json.Replace("\"feature_version\": 1,", "\"feature_version\": 2,"));

        AssertRefusedOnly("R_100-2t-frequency", "feature version 2");
    }

    [Fact]
    public void A_model_whose_ONNX_file_is_broken_is_refused_and_the_reason_logged()
    {
        AddTinyModel();
        AddBrokenModel("R_100-2t-frequency", json => json, onnx: "not an ONNX model"u8.ToArray());

        AssertRefusedOnly("R_100-2t-frequency", "ONNX file can't be loaded");
    }

    [Fact]
    public void A_description_without_its_ONNX_file_is_refused_and_the_reason_logged()
    {
        AddTinyModel();
        AddBrokenModel("R_100-2t-frequency", json => json);
        File.Delete(Path.Combine(_folder, "R_100-2t-frequency.onnx"));

        AssertRefusedOnly("R_100-2t-frequency", "ONNX file can't be loaded");
    }

    [Fact]
    public void Without_a_models_folder_there_are_no_models()
    {
        Directory.Delete(_folder);

        Assert.Empty(Load());

        Directory.CreateDirectory(_folder);   // for Dispose
    }

    /// <summary>Keeps what was logged, to see why a model was refused.</summary>
    private sealed class RecordingLog : ILogger<OnnxModelLoader>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Entries.Add((logLevel, formatter(state, exception)));
    }
}
