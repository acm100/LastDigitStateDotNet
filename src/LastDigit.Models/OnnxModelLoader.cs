using System.Text.Json;
using System.Text.RegularExpressions;
using LastDigit.Core;
using Microsoft.Extensions.Logging;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace LastDigit.Models;

/// <summary>
/// Loads the models the digit study saved in the models folder (docs/specs/model-strategy.md, "Model files" and
/// "Model loader in the bar"): each <c>name.json</c> description with its <c>name.onnx</c> beside it.
/// </summary>
public sealed partial class OnnxModelLoader(string folder, ILogger<OnnxModelLoader> logger) : IDigitModelSource
{
    /// <summary>
    /// Where the digit study saves its models: local app data (~/.local/share on Linux), beside the logs and trades,
    /// as research/src/digitstudy/ladder.py's default_models_folder.
    /// </summary>
    public static string DefaultFolder() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LastDigit", "models");

    public IReadOnlyList<IDigitModel> Load()
    {
        var models = new List<IDigitModel>();
        if (!Directory.Exists(folder))
        {
            Log.NoFolder(logger);   // the digit study hasn't saved any yet
            return models;
        }
        foreach (var path in Directory.EnumerateFiles(folder, "*.json").Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileNameWithoutExtension(path);
            try
            {
                var model = LoadOne(path);
                models.Add(model);
                var description = model.Description;
                Log.Accepted(logger, name, description.Symbol, description.Duration,
                    !description.Gate.Judged ? "not judged" : description.Gate.Passed ? "passed" : "failed",
                    description.Trusted);
            }
            catch (ModelRefusedException refused)
            {
                Log.Refused(logger, name, refused.Message);
            }
        }
        return models;
    }

    private static OnnxDigitModel LoadOne(string path)
    {
        ModelDescription description;
        try
        {
            description = ModelDescriptionFile.Parse(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or IOException)
        {
            // A JSON error says where in the file; an IO error's message would name the path (and the user's folder).
            throw new ModelRefusedException(
                $"its description can't be read ({(ex is IOException ? ex.GetType().Name : ex.Message)})");
        }
        if (description.FeatureVersion != ModelFeatures.Version)
        {
            throw new ModelRefusedException(
                $"it was trained on feature version {description.FeatureVersion}; the bar computes version {ModelFeatures.Version}");
        }
        try
        {
            return new OnnxDigitModel(description, new InferenceSession(Path.ChangeExtension(path, ".onnx")));
        }
        catch (OnnxRuntimeException ex)
        {
            throw new ModelRefusedException($"its ONNX file can't be loaded ({ErrorCodeOf(ex)})");
        }
    }

    /// <summary>"InvalidProtobuf", from "[ErrorCode:InvalidProtobuf] Load model from C:\…": never the path.</summary>
    private static string ErrorCodeOf(OnnxRuntimeException ex) =>
        ErrorCode().Match(ex.Message) is { Success: true } match ? match.Groups[1].Value : "unknown error";

    [GeneratedRegex(@"^\[ErrorCode:(\w+)\]")]
    private static partial Regex ErrorCode();

    /// <summary>Why a model was refused: the whole message is the reason, for the log.</summary>
    private sealed class ModelRefusedException(string reason) : Exception(reason);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "Model {Name} loaded: {Symbol}, Duration {Duration}, the gate {Gate}, trusted: {Trusted}")]
        public static partial void Accepted(ILogger logger, string name, string symbol, int duration, string gate, bool trusted);

        [LoggerMessage(Level = LogLevel.Information, Message = "No models folder: the digit study hasn't saved a model yet")]
        public static partial void NoFolder(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Model {Name} refused: {Reason}")]
        public static partial void Refused(ILogger logger, string name, string reason);
    }
}

/// <summary>One loaded model: its description and its ONNX Runtime session.</summary>
internal sealed class OnnxDigitModel(ModelDescription description, InferenceSession session) : IDigitModel
{
    public ModelDescription Description { get; } = description;

    public IReadOnlyList<double> Predict(IReadOnlyList<int> features)
    {
        var input = new DenseTensor<float>(features.Select(f => (float)f).ToArray(), [1, features.Count]);
        using var results = session.Run([NamedOnnxValue.CreateFromTensor("features", input)]);
        return results.Single().AsEnumerable<float>().Select(p => (double)p).ToArray();
    }

    public void Dispose() => session.Dispose();
}
