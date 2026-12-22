# The chance baseline on R_100

Written 2026-12-22 by `digitstudy report`. The chance baseline gives every digit 10%: it is the yardstick every model in the ladder must beat. For each test **Tick** it "buys" the **Contract** with the best expected profit if that clears the **Minimum Edge**, and the gate judges the result.

## Data

- **Period:** 2026-11-22 to 2026-12-21 (UTC), 1,295,963 Ticks of R_100, one every 2 s as usual.
- **Gaps:** 7, 88 s in all. A **Contract** whose **Duration** a gap falls within is not simulated.
- **Duplicates:** 0, each kept once. **Missing days:** none.
- **Split:** training on the first 60% (777,578 Ticks, to 2026-12-10 00:00:06 UTC); then three test periods, never seen in training:

  1. 172,795 Ticks, 2026-12-10 00:00:08 to 2026-12-13 23:59:56 UTC
  2. 172,795 Ticks, 2026-12-13 23:59:58 to 2026-12-18 00:00:08 UTC
  3. 172,795 Ticks, 2026-12-18 00:00:10 to 2026-12-21 23:59:58 UTC

## Payouts

From `payouts-R_100.csv`: 10 from won Contracts, 0 from the Demo price export, 66 missing. A missing **Contract** can't be bought in the simulation. Where one Duration buys several contract types, the gate holds the win rate against the average **Break-even Rate** of the Contracts bought.

| Contract | Duration | Break-even Rate |
|---|---|---|
| Differs | 1 | 91.74% |
| Matches | 1 | no payout yet |
| Over | 1 | no payout yet |
| Under | 1 | no payout yet |
| Differs | 2 | no payout yet |
| Matches | 2 | no payout yet |
| Over | 2 | no payout yet |
| Under | 2 | no payout yet |

## Results

The gate: in each of the three test periods at least 10,000 simulated Contracts, a win rate above the **Break-even Rate** and a one-sided binomial p < 0.01. **Minimum Edge:** 1% of the Stake.

### Chance baseline, Duration 1

Buys: Differs 0, the best expected profit (-1.90% of the Stake).

**The gate:** failed.

| Test period | Simulated Contracts | Wins | Win rate | Break-even Rate | p-value | Passed |
|---|---:|---:|---:|---:|---:|---|
| 1 | 0 | | | | | no |
| 2 | 0 | | | | | no |
| 3 | 0 | | | | | no |

For reference, without the Minimum Edge, buying the best Contract on every Tick:

| Test period | Simulated Contracts | Wins | Win rate | Break-even Rate | p-value | Passed |
|---|---:|---:|---:|---:|---:|---|
| 1 | 172,795 | 155,515 | 90.00% | 91.74% | 1 | no |
| 2 | 172,793 | 155,304 | 89.88% | 91.74% | 1 | no |
| 3 | 172,794 | 155,478 | 89.98% | 91.74% | 1 | no |

### Chance baseline, Duration 2

Buys: nothing.

**Not judged:** no payouts for this Duration yet.

## Verdict

**Verdict: no edge found.** None of the 1 judged beat its **Break-even Rate** in all three test periods. Judged on the priced Contracts only: Differs at Duration 1.

**Not judged:** Chance baseline, Duration 2 (no payouts for this Duration yet).

66 Contracts have no payout. Run **Export payout table (Demo)** in the bar, then `digitstudy payouts`, to price them.
