using System.Text.Json;
using LastDigit.Core;

namespace LastDigit.Models;

/// <summary>Reads the JSON description the study writes beside each model (research/src/digitstudy/ladder.py, description).</summary>
internal static class ModelDescriptionFile
{
    public static ModelDescription Parse(string json)
    {
        var root = JsonDocument.Parse(json).RootElement;
        var gate = root.GetProperty("gate");
        return new ModelDescription(
            root.GetProperty("symbol").GetString()!,
            root.GetProperty("duration").GetInt32(),
            root.GetProperty("model").GetString()!,
            root.GetProperty("title").GetString()!,
            root.GetProperty("feature_version").GetInt32(),
            root.GetProperty("trusted").GetBoolean(),
            new GateVerdict(
                gate.GetProperty("passed").GetBoolean(),
                gate.GetProperty("judged").GetBoolean(),
                gate.GetProperty("not_judged").GetString()!,
                gate.GetProperty("periods").EnumerateArray().Select(p => new GatePeriod(
                    p.GetProperty("contracts").GetInt32(),
                    p.GetProperty("wins").GetInt32(),
                    p.GetProperty("win_rate").GetDouble(),
                    p.GetProperty("break_even_rate").GetDouble(),
                    p.GetProperty("p_value").GetDouble(),
                    p.GetProperty("passed").GetBoolean())).ToList()),
            root.GetProperty("report").GetString()!);
    }
}
