# 03: The gate, the chance baseline and the first report

**What to build:** The study can give its first verdict.
- **The gate:** a pure function of predictions, outcomes and payouts. Each test period needs at least 10,000 simulated **Contracts**, a win rate above the **Break-even Rate**, and a one-sided binomial p < 0.01. A model passes only if all three test periods pass.
- **The split:** the collected **Ticks** are split in time: the first 60% for training, then three consecutive test periods.
- **Simulated Contracts:** for each test **Tick**, the model's best **Contract** by expected profit (from the payout table) is "bought" if it clears the **Minimum Edge**, and is won or lost by the **Last Digit** of the **Tick** that ends its **Duration**, counted from the **Tick** after the purchase as Deriv does.
- **The chance baseline** (10% for every digit) is run through it for **Durations** 1 and 2.
- **The first report:** a markdown report with the data period, gaps, **Break-even Rates**, win rates, p-values and the verdict, committed in the study's reports folder.

Spec: docs/specs/model-strategy.md (stories 10–12, 17–21, 24–26, "Gate", "Reports").

**Blocked by:** 01: Study project and data collector; 02: Payout table.

**Status:** ready-for-agent

- [ ] On uniformly random synthetic digits, the gate fails every model.
- [ ] On synthetic digits with a planted bias that beats the **Break-even Rate**, a model that knows the bias passes.
- [ ] One failing test period fails the whole gate; fewer than 10,000 simulated **Contracts** in a period fails it.
- [ ] Training never sees **Ticks** from the test periods (checked on the split).
- [ ] The chance baseline runs on the collected R_100 data for **Durations** 1 and 2, and the report states its verdict plainly ("no edge found" if nothing passes).
- [ ] The report is written to the study's reports folder and holds no personal data.
