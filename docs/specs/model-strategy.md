# Spec: the digit study and the Model Strategy

## Problem Statement

The bar offers three **Strategies** (Double, Digit Drought, Over/Under). Each acts on a pattern in the recent **Last Digits**: a rare digit, a **Double**, a **Jump Landing**, a rare end of the digit range. Whether any of these patterns actually predicts the digit a **Contract** settles on is unknown. A few Demo **Contracts** can't tell. Ten Differs wins in a row happen about a third of the time by pure chance, and a Differs **Contract** must win about 92% of the time (its **Break-even Rate**) just to break even.

Deriv describes its Volatility indices as driven by a cryptographically secure random number generator, independent of past ticks. If that holds, no pattern and no model can beat the **Break-even Rate**, and every **Strategy** loses money slowly. The user wants to know whether an edge exists before staking more money. They want to use machine learning to look for one in far more data than the bar shows. They also want a **Model Strategy** they can run in the bar, without risking real money on a model that hasn't proven anything.

## Solution

Two parts, built so that an honest "no edge" answer is a possible and expected outcome:

1. **The digit study**: a separate Python/PyTorch project in the repository (ADR 0005).
   - It downloads 30 days of R_100 **Ticks** from Deriv's public API.
   - It trains models of rising complexity to predict the digit at the end of a 1- or 2-tick **Contract**.
   - It judges every model, and the three existing **Strategies**, against a strict gate: beat the **Break-even Rate** on three later periods of data the model never saw.
   - Each run writes a short report of what passed and what didn't.
   - A model is saved, with its gate result, in a form the bar can run.
2. **The Model Strategy**: a fourth choice in the Strategy window.
   - On every live **Tick** it asks a loaded model for the chance of each digit. It works out the expected profit of every digit **Contract** Deriv offers, and buys the best one if that clears the **Minimum Edge**.
   - It trades only on a **Demo Account** unless its model passed the gate.

## User Stories

### The study's data

1. As a trader, I want 30 days of R_100 **Ticks** downloaded from Deriv's public API, so that the study has enough data (about 1.3 million **Ticks**) to tell an edge from luck.
2. As a trader, I want the download to need no **Login** and no token, so that the study never touches my **Account**.
3. As a trader, I want the download to resume where it stopped when interrupted, so that a dropped connection doesn't mean starting over.
4. As a trader, I want gaps and duplicate **Ticks** in the download detected and reported, so that the study doesn't learn from broken data.
5. As a trader, I want the data stored in my local app data folder next to my trades, outside the repository, so that large data files are never committed.
6. As a trader, I want other Volatility indices added only if R_100 shows something, so that effort goes where it can pay.
7. As a trader, I want the study to use Deriv's real payouts for each contract type and predicted digit, so that the **Break-even Rates** are true and not guessed.
8. As a trader, I want those payouts taken from my contract CSVs where they exist, so that real prices I've already paid are used.
9. As a trader, I want the missing payouts fetched once as a price table through my Demo **Login**, with the token never stored, so that every contract type has a price and no credential is kept.

### The study's models

10. As a trader, I want the study to predict the digit at the end of a 1-tick **Contract** and of a 2-tick **Contract**, so that it covers the **Durations** I trade.
11. As a trader, I want each model to give the probability of every digit 0–9, so that any digit **Contract** can be judged from one prediction.
12. As a trader, I want the chance baseline (10% each) as the first model, so that every other model is compared with pure chance.
13. As a trader, I want a model built on **Digit Frequencies** over 50, 100, 250 and 1000 **Ticks**, so that the idea behind my **Strategies** is tested directly.
14. As a trader, I want a logistic model on my indicators (frequencies, **Doubles**, absence lengths, **Jump Volatility**, recent price changes), so that combinations of them are tested too.
15. As a trader, I want a small sequence network (GRU) over the last ~100 digits, so that patterns no indicator captures get a chance.
16. As a trader, I want each more complex model to count only if it beats the simpler ones, so that complexity is never rewarded for its own sake.

### The gate

17. As a trader, I want every model trained on the first 60% of the data and judged only on the three periods after it, in time order, so that no model is judged on data it has seen.
18. As a trader, I want a model to pass only if its simulated **Contracts** beat the **Break-even Rate** in all three test periods, so that one lucky period can't pass it.
19. As a trader, I want at least 10,000 simulated **Contracts** per test period, so that the win rate is measured precisely.
20. As a trader, I want each test period to clear a one-sided binomial test at p < 0.01, so that trying many models doesn't produce a pass by luck.
21. As a trader, I want the gate shown to reject purely random digits and to accept data with a planted bias, so that I can trust its verdict either way.
22. As a trader, I want the same gate applied to the Double, Digit Drought and Over/Under **Strategies**, replayed over the same data, so that I learn whether my existing **Strategies** pay.
23. As a trader, I want those replays to follow exactly the rules the bar uses, including the **Waiting Time** and one **Contract** at a time, so that the backtest says what the bar would have done.

### The reports

24. As a trader, I want each study run to write a short report with the data period, each model's and each **Strategy**'s win rate against its **Break-even Rate**, and the verdict, so that I can read the answer without running code.
25. As a trader, I want the reports committed to the repository, so that I keep a history of everything tried.
26. As a trader, I want a "no edge found" verdict stated plainly when nothing passes, so that I'm not misled by near misses.

### Getting a model into the bar

27. As a trader, I want each saved model to come with a description of its Volatility index, **Duration**, expected features and gate result, so that the bar knows what the model is for and whether it is trusted.
28. As a trader, I want models loaded from a models folder in my local app data, so that a new study result is used without rebuilding the app.
29. As a trader, I want the bar to refuse a model whose features don't match what the bar computes, so that a model never runs on inputs it wasn't trained on.
30. As a trader, I want the features computed identically in the study and in the bar, proven by shared test values, so that the live model sees what it learned from.

### The Model Strategy

31. As a trader, I want the **Model Strategy** as a fourth choice in the Strategy window's dropdown, so that I can run it like the others.
32. As a trader, I want it to show which model is loaded and its gate result, so that I always know what is trading.
33. As a trader, I want it offered only for the Volatility index and **Duration** its model was trained on, so that a model is never used outside what it learned.
34. As a trader, I want a clear message when no model fits the current Volatility index and **Duration**, so that I know why it can't start.
35. As a trader, I want it to consider every digit **Contract**: Differs and Matches on each digit, Over and Under on each predicted digit Deriv allows, so that the model, not a toggle, chooses the best one.
36. As a trader, I want expected profit computed from the model's probabilities and Deriv's payouts, so that the choice reflects real prices.
37. As a trader, I want it to buy only when the best expected profit is at least the **Minimum Edge** of the **Stake** (default 1%), so that marginal or doubtful predictions are skipped.
38. As a trader, I want to change the **Minimum Edge** in the window, and have it remembered, so that I can be stricter or looser.
39. As a trader, I want the Differs/Matches toggle hidden for the **Model Strategy**, so that the window shows only what applies.
40. As a trader, I want the **Model Strategy** to trade only on a **Demo Account** while its model hasn't passed the gate, so that real money is never staked on an unproven model.
41. As a trader, I want the window to say "Demo only: this model has not beaten the Break-even Rate" when a Real **Account** is active, so that I know why Start is refused.
42. As a trader, I want the **Model Strategy** to share the **Base Stake**, **Win Compounding**, **Waiting Time**, **Loss Limit**, one **Contract** at a time, the automatic stops and the feed pause, so that it behaves like the other **Strategies**.
43. As a trader, I want its **Contracts** recorded under the **Model Strategy** with the chosen type and digit, in the window, the log and the CSV, so that I can compare it with the others.
44. As a trader, I want the log to show, for each **Contract**, the expected profit and the model's probability for the chosen outcome, so that I can check its reasoning afterwards.

## Implementation Decisions

- **Two code bases (ADR 0005).** The study is a Python project in its own folder of the repository, using PyTorch, with pytest for its tests and a pinned dependency list. The bar stays .NET and runs models with ONNX Runtime; it never calls Python.
- **Collector.** It talks to the public **Tick** endpoint (as in ADR 0002) and covers the 30 complete UTC days before today, newest day first. Each day is asked for in half-hour windows, asked again whenever a page comes back full, and saved as one file per day with a progress marker, so a run resumes with the first unfinished day. A dropped connection is retried automatically. It records in a data summary the gaps (intervals longer than the symbol's usual spacing, the period's edges included) and duplicate **Ticks** (each kept once). Storage is the user's local app data, in a research folder beside the trades.
- **Payout table.** Payouts are per contract type, predicted digit and **Duration**. They come from the contract CSVs first. A one-off fetch fills the rest, asking Deriv for a price ("proposal") over a Demo connection, using the existing Login flow with the token held in memory only. The table is stored with the data, not in the repository.
- **Features.** One versioned feature definition, written once in each language:
  - **Digit Frequencies** over 50/100/250/1000 **Ticks** (as counts, with the number of **Ticks** held, so that every feature is a whole number and both languages agree exactly);
  - **Double** counts;
  - the absence length of each digit;
  - the **Jump Volatility**'s upward and downward averages;
  - recent price changes;
  - the last ~100 digits (for the sequence model).

  Every feature is computed only from **Ticks** up to and including the newest one, never later ones.
- **Feature test vectors.** A committed file of short **Tick** sequences with their expected feature values. The Python and C# test suites both load it and must reproduce it exactly. A change to the features bumps the feature version, and the bar refuses a model with another version.
- **Target and model ladder.** The target is the **Last Digit** of the **Tick** that ends a 1- or 2-tick **Contract**, counted from the **Tick** after the purchase as Deriv does. Models output ten probabilities. The ladder is: chance, frequency counts, a logistic model on the features, a small GRU. Every model is trained on the first 60% of the data.
- **Simulated Contracts.** For each test **Tick**, a model's best **Contract** by expected profit is "bought" if it clears the **Minimum Edge**. The gate counts its wins against that contract type's **Break-even Rate**, from the payout table. When a model or **Strategy** buys several contract types, its win rate is held against the average **Break-even Rate** of the **Contracts** it bought (the same as more wins than the sum of their **Break-even Rates**), and the binomial test uses that average, which is cautious.
- **Gate.** Three consecutive test periods follow the training data. Each needs at least 10,000 simulated **Contracts**, a win rate above the **Break-even Rate**, and a one-sided binomial p < 0.01. A model passes only if all three periods pass. The gate is a pure function of predictions, outcomes and payouts, so it can be tested on synthetic data.
- **Backtests.** The Double, Digit Drought and Over/Under rules are reimplemented in Python. They replay the data with the **Waiting Time** and one-**Contract**-at-a-time rules, and their results go through the same gate.
- **Reports.** Each run writes a markdown report (data period, gaps, each model's and each **Strategy**'s win rate, **Break-even Rate**, p-values and verdict) to a reports folder in the study, and it is committed.
- **Model files.** A model that the study saves is an ONNX file plus a JSON description file. The description holds the symbol, the **Duration**, the feature version, the gate result (passed or not, with per-period win rates and p-values) and the study report's name. Models go to a models folder in the user's local app data.
- **Model loader in the bar.** It reads the models folder. It accepts a model only if its description parses, its feature version matches the bar's, and its ONNX file loads. It sits behind a small interface (given the features, return ten probabilities), so the Strategy view model is tested with a fake model.
- **Model Strategy in the bar.** A fourth `StrategyKind`, using the existing Strategy window, settings and records:
  - **On each Tick.** On every live **Tick** (after the **Waiting Time**, with no **Contract** open), it computes the features over the bar's **Ticks** and asks the model for probabilities. It then evaluates every offered **Contract** against the payout table and buys the best one if its expected profit is at least the **Minimum Edge** times the **Stake**.
  - **Choices.** The Differs/Matches toggle is hidden. The **Duration** choices shrink to those the loaded models cover (1 or 2).
  - **Demo lock.** While the model has not passed the gate, Start is refused on a Real **Account** with the message from story 41.
  - **Settings and log.** The **Minimum Edge** is a remembered setting (default 1%, between 0% and 50%). Each buy logs the expected profit and the probability of the chosen outcome.
- **Glossary.** **Break-even Rate**, **Model Strategy** and **Minimum Edge** are in GLOSSARY.md; code, UI and reports use them.

## Testing Decisions

- **What a good test is here.** It checks behaviour through a public boundary, never internals, and its expected values come from an independent source: hand-worked examples, planted data, known statistics. Expected values must not be recomputed the way the code computes them.
- **Seams (agreed with the user):**
  1. **Collector, through a fake Deriv connection** (pytest). Chunked download, resuming after an interruption, gap and duplicate detection.
  2. **The gate, as a pure function** (pytest). Uniformly random digits must fail; digits with a planted bias above the **Break-even Rate** must pass; one bad test period must fail the whole gate; too few simulated **Contracts** must fail.
  3. **Backtests on fixed Tick sequences** (pytest). Each Python **Strategy** replay buys on exactly the **Ticks**, digits and types that the C# view-model tests already pin for the same sequences.
  4. **Feature test vectors** (pytest and xUnit). Both languages reproduce the committed expected values exactly.
  5. **The Strategy view model with a fake model** (xUnit, the main seam, as for the other **Strategies**): the best expected-profit **Contract** is bought; nothing is bought below the **Minimum Edge**; the Demo lock refuses Start on a Real **Account** for an unpassed model; and the model is used only for its symbol and **Duration**. Plus the shared rules: **Waiting Time**, one **Contract** at a time, **Loss Limit**.
  6. **The model loader with a tiny real ONNX file** (xUnit): it loads and predicts; a bad description or a mismatched feature version is refused.
- **Prior art.** The Strategy view-model tests (live **Ticks** through the bar's fake feed, Trade Mode on a scripted connection, a fake clock), the Deriv connection tests through a fake transport, and the CSV writer tests.
- **Not tested.** Whether any model is good: that is what the gate and the reports measure, not the test suite.

## Out of Scope

- Volatility indices other than R_100, until R_100 shows an edge.
- **Durations** other than 1 and 2 **Ticks**.
- Retraining models inside the bar, or online learning while trading.
- Running Python from the bar, or any server.
- Any guarantee of profit: a "no edge found" verdict is a valid, expected outcome.
- Real-money use of an unpassed model, by any setting.

## Further Notes

- If the digits are as random as Deriv says, the study will report "no edge found" for every model and every existing **Strategy**, and the **Model Strategy** will stay Demo-only. That answer is worth having before more money is staked.
- With about 1.3 million **Ticks**, each test period holds about 170,000 **Ticks**. If a model buys on most of them, the study can detect a win rate a few tenths of a point above a 92% **Break-even Rate** (fewer simulated **Contracts** need a larger edge). A smaller edge would be invisible, and also too small to be worth trading.
- The payout table should be refreshed if Deriv's prices change. The report names the payout table it used.
