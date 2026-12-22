# The digit study

An offline study of whether anything predicts the **Last Digit** of Deriv's Volatility indices well enough to beat a **Contract**'s **Break-even Rate**. See [docs/specs/model-strategy.md](../docs/specs/model-strategy.md) for what it does and why, and [ADR 0005](../docs/adr/0005-research-in-pytorch-models-run-through-onnx.md) for why it is Python/PyTorch beside the .NET bar.

## Setup

Requires [uv](https://docs.astral.sh/uv/). Dependencies are pinned in `uv.lock`.

```
cd research
uv sync
uv run pytest
```

## Collecting data

```
uv run digitstudy collect --symbol R_100 --days 30
```

This downloads the 30 complete UTC days before today from Deriv's public API. It needs no Login and no token. Every day is saved as it finishes:

- **Where it goes:** `%LOCALAPPDATA%\LastDigit\research\R_100\` (`~/.local/share/LastDigit/research` on Linux), beside the bar's trades and outside the repository.
- **Interruptions:** an interrupted run resumes with the first unfinished day; the command retries a dropped connection by itself.
- **What's saved:** one file per day, `ticks-YYYY-MM-DD.csv`, with columns `quote_time` (Unix seconds), `quote` (at the symbol's pip size) and `last_digit`.
- **Summary:** `summary.md` lists the period, the number of Ticks, any missing days, gaps (intervals longer than the usual spacing between Ticks, a single missing Tick included) and duplicate Ticks (each kept once).
- **Endpoint:** `--endpoint` sets Deriv's public endpoint (ADR 0002).
