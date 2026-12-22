using System.Text.Json;
using LastDigit.Core;

namespace LastDigit.Models;

/// <summary>Reads the JSON description the study writes beside each model (research/src/digitstudy/ladder.py, description).</summary>
internal static class ModelDescriptionFile
{
    /// <summary>The description, and the number of features the model takes.</summary>
    /// <exception cref="FormatException">Not a description: why, never the file's path.</exception>
    public static (ModelDescription Description, int FeatureSize) Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var gate = Part(root, "gate");
            var description = new ModelDescription(
                Text(root, "symbol"),
                Whole(root, "duration"),
                Text(root, "model"),
                Text(root, "title"),
                Whole(root, "feature_version"),
                Flag(root, "trusted"),
                new GateVerdict(
                    Flag(gate, "passed"),
                    Flag(gate, "judged"),
                    Text(gate, "not_judged"),
                    [.. Value(gate, "periods", JsonValueKind.Array).EnumerateArray().Select(p => new GatePeriod(
                        Whole(p, "contracts"),
                        Whole(p, "wins"),
                        Value(p, "win_rate", JsonValueKind.Number).GetDouble(),
                        Value(p, "break_even_rate", JsonValueKind.Number).GetDouble(),
                        Value(p, "p_value", JsonValueKind.Number).GetDouble(),
                        Flag(p, "passed")))]),
                Text(root, "report"));
            return (description, Whole(root, "feature_size"));
        }
        catch (JsonException ex)
        {
            throw new FormatException(ex.Message, ex);   // where in the file, e.g. "LineNumber: 33"
        }
    }

    private static JsonElement Value(JsonElement parent, string name, JsonValueKind kind) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) && value.ValueKind == kind
            ? value
            : throw new FormatException($"\"{name}\" should be {Article(kind)}");

    private static string Text(JsonElement parent, string name) => Value(parent, name, JsonValueKind.String).GetString()!;

    private static JsonElement Part(JsonElement parent, string name) => Value(parent, name, JsonValueKind.Object);

    private static int Whole(JsonElement parent, string name) =>
        Value(parent, name, JsonValueKind.Number).TryGetInt32(out var whole)
            ? whole
            : throw new FormatException($"\"{name}\" should be a whole number");

    private static bool Flag(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value)
        && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : throw new FormatException($"\"{name}\" should be true or false");

    private static string Article(JsonValueKind kind) => kind switch
    {
        JsonValueKind.String => "a text",
        JsonValueKind.Number => "a number",
        JsonValueKind.Array => "a list",
        _ => "an object",
    };
}
