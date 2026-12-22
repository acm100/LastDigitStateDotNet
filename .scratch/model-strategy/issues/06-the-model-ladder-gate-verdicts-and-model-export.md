# 06: The model ladder, its gate verdicts and model export

**What to build:** The study trains the models above the chance baseline for **Durations** 1 and 2, on the first 60% of the data:
- frequency counts over the **Timeline Lengths**;
- a logistic model on the shared features;
- a small GRU over the last ~100 digits.

Each outputs ten digit probabilities and goes through the gate, and a more complex model counts only if it beats the simpler ones. The report gains a section per model. Every trained model is exported as an ONNX file plus a JSON description to the models folder in the local app data. The description holds the symbol, the **Duration**, the feature version, the gate result with per-period win rates and p-values, and the report's name.

Spec: docs/specs/model-strategy.md (stories 13–16, 27, "Target and model ladder", "Model files").

**Blocked by:** 03: The gate, the chance baseline and the first report; 05: Shared features and test vectors.

**Status:** ready-for-agent

- [ ] Each model trains only on the training period and is judged only on the three test periods.
- [ ] The report lists every model's verdict for both **Durations**, and says whether it beat the simpler models.
- [ ] Each exported ONNX file, run on the test vectors' features, gives the same probabilities as the PyTorch model (within float tolerance).
- [ ] Each description file records symbol, **Duration**, feature version and gate result; a model that failed the gate says so.
- [ ] A tiny exported model is kept as a test fixture for ticket 07.
