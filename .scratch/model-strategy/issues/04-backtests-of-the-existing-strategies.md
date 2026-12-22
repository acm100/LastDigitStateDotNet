# 04: Backtests of the Double, Digit Drought and Over/Under Strategies

**What to build:** The study answers whether the user's existing **Strategies** pay. Each **Strategy**'s rule is reimplemented in Python:
- the **Double Strategy**, with the **Minimum Absence**;
- the **Digit Drought Strategy**, with **Jump Landings** at the **Average Period**;
- the **Over/Under Strategy**.

Each is replayed over the test periods with the **Timeline Length**, the **Waiting Time** and one **Contract** at a time. Its **Contracts** are judged by the same gate against their **Break-even Rates**, and each gets a section in the report, per **Duration** and per setting used.

Spec: docs/specs/model-strategy.md (stories 22–23, "Backtests").

**Blocked by:** 03: The gate, the chance baseline and the first report.

**Status:** ready-for-agent

- [ ] On the fixed **Tick** sequences that the C# Strategy view-model tests use, each Python replay buys on exactly the same **Ticks**, with the same contract type and digit.
- [ ] The **Waiting Time** and one-**Contract**-at-a-time rules hold in the replay (a test with a short **Waiting Time** sequence).
- [ ] Each **Strategy**'s win rate, **Break-even Rate**, p-value and verdict appear in the report for the collected R_100 data.
