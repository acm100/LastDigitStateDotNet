# 07: Model loader in the bar

**What to build:** The bar finds the models in the models folder in the user's local app data and runs them with ONNX Runtime, never Python. Given the shared features of the newest **Tick**, a loaded model returns the ten digit probabilities. It is accepted only if all of these hold:
- its description parses;
- its feature version matches the bar's;
- its ONNX file loads.

A refused model is logged with the reason. The loader sits behind a small interface (features in, ten probabilities out), so the Strategy view model can be tested with a fake model.

Spec: docs/specs/model-strategy.md (stories 28–29, "Model loader in the bar").

**Blocked by:** 05: Shared features and test vectors; 06: The model ladder, its gate verdicts and model export.

**Status:** ready-for-agent

- [ ] The tiny real ONNX fixture from ticket 06 loads and returns probabilities that match the study's output for the same features.
- [ ] A model with an unreadable description, another feature version, or a broken ONNX file is refused with its reason logged.
- [ ] Each accepted model exposes its symbol, **Duration** and gate result.
- [ ] Both heads still build without new warnings (ONNX Runtime added to the Windows and Linux heads).
