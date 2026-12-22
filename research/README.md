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

## The payout table

The study prices each simulated **Contract** at what 1.00 of **Stake** pays back on a win, for every digit **Contract** Deriv offers at 1 and 2 ticks (Differs and Matches 0–9, Over 0–8, Under 1–9: 76 in all). It takes these payouts from two sources, best first:

1. **Your won Contracts:** the bar's contract CSVs (`%LOCALAPPDATA%\LastDigit\trades\contracts-*.csv`, older headers included). The newest won **Contract** of each kind on the symbol counts.
2. **The Demo price export:** in the bar, log in to a Demo account, turn **Trade Mode** on and choose **Export payout table (Demo)** from the menu. The bar asks Deriv for a price on each of the 76 Contracts, at most one a second, even those you have won (the merge prefers your won Contracts anyway). It stops, writing nothing, if **Trade Mode** leaves the **Demo Account**. It buys nothing. It writes `payouts-export-R_100.csv` to the research folder. No token, OTP or WebSocket URL goes into the file or the log.

```
uv run digitstudy payouts --symbol R_100
```

This merges both sources into `payouts-R_100.csv` in the research folder: one row per **Contract**, with columns `contract_type`, `digit`, `duration`, `payout_per_stake`, `source` (`won`, `export` or `missing`) and `missing_reason` (Deriv's reason when it refused a price, or that the bar hasn't exported yet). The command prints the same summary. `--trades` and `--root` change the folders.

## The gate and the reports

```
uv run digitstudy report --symbol R_100
```

This splits the collected **Ticks** in time: the first 60% for training, then three test periods that training never sees. It runs the chance baseline (every digit 10%) and the backtests of the bar's **Strategies** through the gate for **Durations** 1 and 2. For each test **Tick** the baseline "buys" the **Contract** with the best expected profit from the payout table if that clears the **Minimum Edge** (1% of the **Stake**). The **Contract** is won or lost on the **Last Digit** of the **Tick** that ends its **Duration**, counted from the **Tick** after the purchase. A **Contract** whose **Duration** a gap falls within is left out.

The gate passes a model only if each of the three test periods has at least 10,000 simulated **Contracts**, a win rate above the **Break-even Rate** and a one-sided binomial p < 0.01.

**Backtests:** the Double, Digit Drought and Over/Under **Strategies** are reimplemented in Python (`backtest.py`) with the bar's exact rules, checked on the same **Tick** sequences as the C# Strategy tests. They are replayed over the test periods with the bar's **Tick Window** of 1000 **Ticks**, one **Contract** at a time and the shortest **Waiting Time** (1 minute), per **Duration** and per setting (Differs or Matches, **Minimum Absence** 5 or 10, **Average Period** 5 or 20, **Timeline Length** 100 or 1000 for Over/Under). With a 1-minute **Waiting Time** a test period of a few days holds only a few thousand **Contracts**, so as the bar runs them they can't reach the gate's 10,000 (the report works out the most). Each also shows the rule alone, without the **Waiting Time**, for reference. A **Strategy** whose **Contracts** have no payout yet is listed as not judged.

The report, `YYYY-MM-DD-study-R_100.md`, goes to `research/reports/` and is committed. It holds the data period, gaps, the payout table used, **Break-even Rates**, win rates, p-values and the verdict, and no personal data. For reference it also shows what buying the best **Contract** on every **Tick** would have won without the **Minimum Edge**.

## The features

`features.py` defines what a model sees, version 1: 175 whole numbers per **Tick**, from the bar's **Tick Window** (that **Tick** and up to 999 before it, never a later one):
- the **Ticks** held;
- each digit's count over the newest 50, 100, 250 and 1000 **Ticks**;
- **Doubles** per digit among the newest 100;
- the **Ticks** since each digit last appeared;
- the **Jump Volatility**'s averages at **Average Periods** 5 and 20;
- the last 10 price changes in pips;
- the last 100 **Last Digits**.

The bar computes the same in `LastDigit.Core/ModelFeatures.cs` (ADR 0005). `feature-test-vectors.json` holds hand-checked cases that both test suites must reproduce exactly. Change a feature and you must bump the feature version in all three places.

## The model ladder and the model files

`digitstudy report` also trains the model ladder for **Durations** 1 and 2, on the training **Ticks** only (`models.py`, `ladder.py`):
- **frequency counts:** a softmax over the **Digit Frequencies** at 50, 100, 250 and 1000 **Ticks**;
- **a logistic model** on the indicators: frequencies, **Doubles**, **Ticks** since each digit, **Jump Volatility** and price changes;
- **a small GRU** over the last 100 **Last Digits**.

Each is trained on a random sample of at most 400,000 training **Ticks**, for 2 passes. Each predicts the ten digit probabilities on every test **Tick** and goes through the gate as the chance baseline does. A model counts only if it also beats every simpler model (the chance baseline first): it needs a lower test log-loss than each of them in all three test periods. The report shows each model's log-loss beside chance's ln 10 = 2.3026.

Every model is saved for the bar in `%LOCALAPPDATA%\LastDigit\models\`, as `R_100-1t-logistic.onnx` and so on. Each takes `features` [rows, 175] and gives `probabilities` [rows, 10], and ONNX Runtime is checked against PyTorch on the test vectors. Beside each is a `.json` description: symbol, **Duration**, feature version, the gate result with each period's win rate and p-value, whether its test log-loss beat the simpler models', the report's name, and `trusted`: true only if it passed the gate *and* beat the simpler models. The bar goes by `trusted`. A model that failed the gate says so.

`uv run digitstudy fixture` writes the tiny model the bar's tests load (`tests/LastDigit.Tests/Fixtures`).
