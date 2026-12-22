# Research in Python with PyTorch; models run in the app through ONNX

The study into whether anything predicts the Last Digit lives in a separate Python folder in this repository and uses PyTorch. A model that the study produces reaches the .NET app as an ONNX file, run with ONNX Runtime, so the app never needs Python. We chose this because the study needs PyTorch's research tooling (quick experiments, statistics, plotting), while the app only needs to evaluate a finished model on each Tick.

## Considered Options

- **ML inside .NET (TorchSharp or ML.NET)**: one language, and the model would be trained by the same code that runs it. Rejected, because experimenting is much slower there, and its research ecosystem (notebooks, statistics libraries) is far thinner.
- **The app calls a Python service**: the model would be used exactly as trained. Rejected, because the bar would depend on a second process, and on Python being installed, before it could trade.

## Consequences

- The features a model expects are computed twice: in Python for training, and in C# for live use. The model's description file names its features and their version, and a shared set of test vectors must give the same feature values in both languages, otherwise the live model would see different inputs than it was trained on.
