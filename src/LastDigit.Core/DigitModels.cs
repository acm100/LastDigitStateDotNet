namespace LastDigit.Core;

/// <summary>
/// A model of the Model Strategy (docs/specs/model-strategy.md, "Model loader in the bar"): given the
/// <see cref="ModelFeatures"/> of the newest Tick, the probability of each Last Digit the Contract settles on.
/// Disposing it frees what it holds (an ONNX session, for the real ones).
/// </summary>
public interface IDigitModel : IDisposable
{
    ModelDescription Description { get; }

    /// <summary>Ten probabilities, for digits 0 to 9, from <see cref="ModelFeatures.Compute"/>'s values.</summary>
    IReadOnlyList<double> Predict(IReadOnlyList<int> features);
}

/// <summary>Finds the models the study saved. Each call loads them afresh; the caller disposes what it gets.</summary>
public interface IDigitModelSource
{
    /// <summary>Every model that was accepted. A refused one is logged with its reason, never returned.</summary>
    IReadOnlyList<IDigitModel> Load();
}

/// <summary>
/// What a model is for and whether it is trusted, from the description the study saves beside it.
/// <see cref="Trusted"/> is what the bar goes by: the gate passed and the model's test log-loss beat every simpler
/// model's.
/// </summary>
/// <param name="SymbolCode">The Volatility index it was trained on, e.g. "R_100".</param>
/// <param name="Kind">Which model of the study's ladder: "frequency", "logistic" or "gru".</param>
/// <param name="Title">The model as the study's report names it, e.g. "Frequency counts".</param>
public sealed record ModelDescription(
    string SymbolCode,
    int Duration,
    string Kind,
    string Title,
    int FeatureVersion,
    bool Trusted,
    GateVerdict Gate,
    string Report);

/// <summary>The gate's result for a model: passed in all three test periods, or not judged (and why).</summary>
public sealed record GateVerdict(bool Passed, bool Judged, string NotJudgedReason, IReadOnlyList<GatePeriod> Periods)
{
    /// <summary>"passed", "failed" or "not judged".</summary>
    public string Text => !Judged ? "not judged" : Passed ? "passed" : "failed";
}

/// <summary>One test period through the gate.</summary>
public sealed record GatePeriod(int Contracts, int Wins, double WinRate, double BreakEvenRate, double PValue, bool Passed);
