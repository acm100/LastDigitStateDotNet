# Spec: the Strategy (automatic Matches/Differs Contracts)

Status: ready for implementation · Terms: see GLOSSARY.md · Related ADRs: 0003 (Trade Mode on its own connection), 0004 (Login)

## Problem Statement

The bar shows which digit is the **Least Frequent Digit** over the **Timeline Length**, and **Trade Mode** can now reach the user's **Account**, but buying **Contracts** on what the bar shows is still manual. To act on a pattern the user watches for (the **Least Frequent Digit** has shown a **Double**, and a new **Tick** ends in it), they have to spot the moment and place the **Contract** by hand within seconds, keep their own record of wins and losses, and remember how much to stake next. That is slow, error-prone, and makes it impossible to judge whether the pattern pays.

## Solution

A **Strategy** window, opened from the bar, that buys **Contracts** automatically in **Trade Mode** for the observed **Symbol**, one at a time:

- On every live **Tick**, it takes the **Least Frequent Digit** over the **Timeline Length**. If that digit has at least one **Double** in those **Ticks**, and the **Waiting Time** since the last **Contract** has passed, the first **Tick** that ends in that digit triggers a **Contract** on it.
- A toggle chooses Differs or Matches. The user sets the **Base Stake**, the **Duration** (1–10 **Ticks**), the **Waiting Time** (1 minute to 24 hours), an optional **Loss Limit**, and **Win Compounding** on or off.
- The window shows each **Contract** and the **Strategy Run**'s wins, losses, win rate and net profit. Every **Contract** is also appended to a daily CSV file and written to the log.
- The **Strategy** stops when the user presses Stop or closes the window, and on its own when **Trade Mode** goes off, the **Symbol** changes, the feed stops being live, or the **Loss Limit** is reached.

## User Stories

1. As a trader, I want to open a Strategy window from a bar button, so that the automatic trading has its own place.
2. As a trader, I want to open the Strategy window from the bar's right-click menu as well, so that it is reachable the same way as the other windows.
3. As a trader, I want at most one Strategy window, brought forward if already open, so that I never run two Strategies by accident.
4. As a trader, I want the Strategy window to show the Active Account's badge (red for a Real Account), so that I always see whose money is used.
5. As a trader, I want Start to be possible only while Trade Mode is on, so that the Strategy never runs without a Login and an Active Account.
6. As a trader, I want a toggle between Differs and Matches, so that I can choose which Contract type the Strategy buys.
7. As a trader, I want to enter the Base Stake, so that I control how much each Contract risks.
8. As a trader, I want a Win Compounding checkbox, so that after a win the next Stake grows by that win's profit (about 0.087 per 1 staked on Differs).
9. As a trader, I want the Stake to return to the Base Stake after a loss, so that compounding never chases losses.
10. As a trader, I want every Contract to use the Base Stake when Win Compounding is off, so that the risk per Contract is constant.
11. As a trader, I want to set the Duration from 1 to 10 Ticks, so that I choose when each Contract settles.
12. As a trader, I want to set the Waiting Time as a number of minutes or hours, from 1 minute to 24 hours, so that Contracts are spaced as far apart as I want.
13. As a trader, I want the Waiting Time to count from when the previous Contract settled, so that Contracts never overlap and the gap is real.
14. As a trader, I want the first Contract after Start to be possible straight away, so that I don't wait a full Waiting Time for nothing.
15. As a trader, I want the Strategy to use the bar's Timeline Length, so that it acts on exactly the Ticks I am looking at.
16. As a trader, I want the Strategy to pick the Least Frequent Digit (the smallest digit on a tie), so that it matches the digit the bar marks green.
17. As a trader, I want a Contract only when the Least Frequent Digit has at least one Double within the Timeline Length, so that the pattern I trust is present.
18. As a trader, I want no fallback to the next-rarest digit when the Least Frequent Digit has no Double, so that the rule stays exactly as I defined it.
19. As a trader, I want the Contract bought on the first live Tick that ends in the Least Frequent Digit, so that I act at the moment the pattern completes.
20. As a trader, I want the digit and the Double check recomputed on every Tick, so that the Strategy follows the market as it moves.
21. As a trader, I want only one Contract open at a time, so that my exposure never multiplies.
22. As a trader, I want Matches to use the same digit and conditions as Differs, so that the toggle changes only the Contract type.
23. As a trader, I want to set an optional Loss Limit, so that the Strategy stops itself when the Strategy Run's net loss reaches it.
24. As a trader, I want to switch the Loss Limit off with a checkbox, so that I can test without it.
25. As a trader, I want the Loss Limit to count the net result of the Strategy Run, so that earlier wins offset later losses.
26. As a trader, I want the Strategy to stop when Trade Mode goes off, so that it never acts without its connection.
27. As a trader, I want the Strategy to stop when I switch the Volatility index, so that it never trades a Symbol I didn't start it on.
28. As a trader, I want the Strategy to stop when the feed is not live, so that it never acts on stale Ticks.
29. As a trader, I want the Strategy to stop when I close its window, so that it can never run unseen.
30. As a trader, I want a Contract that was already bought to be followed to its result even after a stop, so that no outcome goes unrecorded.
31. As a trader, I want the reason for every automatic stop shown in the window and written to the log, so that I know why it stopped.
32. As a trader, I want a buy that Deriv rejects not to stop the Strategy, so that a passing refusal doesn't end the Strategy Run.
33. As a trader, I want a rejected buy recorded as Rejected with Deriv's reason, so that I can see what went wrong.
34. As a trader, I want the Waiting Time to start again after a rejected buy, so that Deriv is never flooded with attempts.
35. As a trader, I want to see each Contract with its time, Symbol, digit, type, Stake, result and profit, so that I can follow what the Strategy did.
36. As a trader, I want to see the Strategy Run's wins, losses, win rate and net profit, so that I can judge whether the pattern pays.
37. As a trader, I want the current state shown (waiting for the Waiting Time, watching for the digit, Contract open, stopped and why), so that I always know what the Strategy is doing.
38. As a trader, I want every settled or rejected Contract appended to a CSV file for that day, so that I can analyse my history in Excel or Python.
39. As a trader, I want the CSV kept outside the repository, next to the logs, so that my trading history is never committed.
40. As a trader, I want the CSV to use a dot as decimal separator and ISO times, so that it reads the same in any tool and locale.
41. As a trader, I want an Open folder button, so that I can find the CSV files quickly.
42. As a trader, I want every Contract written to the log as well, so that the history also survives in the log files.
43. As a trader, I want the Strategy's settings remembered between app runs, so that I don't re-enter them each time.
44. As a trader, I want the grown Stake and the Strategy Run's results not to be remembered, so that every Strategy Run starts clean from the Base Stake.
45. As a trader, I want the Strategy never to start by itself when the app opens, so that nothing trades without my say.
46. As a trader, I want invalid settings (a Stake of zero, a Duration outside 1–10, a Waiting Time outside 1 minute–24 hours) refused before Start, so that no Contract is bought with wrong parameters.
47. As a trader, I want a Contract only when the digit has not appeared in the last 5 to 10 Ticks (the Minimum Absence, my choice, default 5), so that I don't trade a digit that has just shown up.
48. As a trader, I want the triggering Tick left out of the frequencies, the Double and the absence it is judged by, so that the Tick doesn't count against itself.
49. As a trader, I want a Contract whose result never arrives counted as Unknown, apart from the Rejected ones, and the Strategy stopped with the reason, so that I check the Deriv statement before anything else is bought.
50. As a trader, I want Start, and any new Strategy window, held back while a Contract is still open, so that two Contracts are never open at once.

## Implementation Decisions

- **Contract buying lives on the trade connection.** The connection Trade Mode keeps to the Active Account (ADR 0003) gains one operation: buy a Contract (type, digit, Duration, Stake, Symbol) and report how it settled: won or lost, payout, profit, Deriv's contract id. A refused buy is reported as a rejection with Deriv's reason, not as a lost Login. A refused Login still ends the connection as today.
- **Deriv protocol, new options API** (field names as in the request schemas, checked 2026-12-22):
  - A one-off `proposal` (no subscription; Deriv does not stream digit proposals for the Volatility indices) with `contract_type` `DIGITDIFF` or `DIGITMATCH`, `barrier` = the digit as text, `duration` + `duration_unit` `t`, `basis` `stake`, `amount` = Stake, `currency` = the Active Account's currency, `underlying_symbol` = the Symbol's code.
  - Then `buy` with the **proposal id** and `price` = the proposal's ask price. Buying by proposal id cannot buy twice; buying with parameters can (Deriv best practices), so it is not used.
  - Then `proposal_open_contract` with `subscribe` for the bought contract; it is settled when `is_sold` is set, after which the subscription is forgotten.
  - The response field names of all three are not in the docs' prose. They are taken from Deriv's response schemas during implementation and confirmed on a Demo Account, the same way the account fields were.
- **Rate limits.** Deriv allows 80 proposal/buy/open-contract requests a minute per user. One Contract at a time plus a Waiting Time of at least 1 minute keeps the Strategy far below that.
- **Strategy view model (Presentation).** One per open Strategy window, disposed when it closes, like the Frequency History. It follows the bar's live Ticks, Timeline Length and Symbol, Trade Mode's state and Active Account, and the Feed Status. It holds the Strategy Run's state: idle, waiting (Waiting Time), watching (for the digit), Contract open, stopped with reason.
- **Trigger rule** (on every live Tick, while running): not stopped; no Contract open; Waiting Time passed since the last settlement or rejection (or this is the first Contract of the Strategy Run); over the Timeline Length of Ticks *before* this Tick, the Least Frequent Digit (smallest on a tie) has at least one Double and does not appear in the last Minimum Absence (5–10, default 5) of them; the Tick's Last Digit is that digit. The rule reads the same Tick Window the bar shows.
- **Open Contract.** Trade Mode knows whether a Contract is open, so Start and every Strategy window (also one opened after a window was closed mid-Contract) wait for it to settle.
- **Unknown result.** When the buy's answer is lost or the result does not come within the settle timeout (2 minutes), the Contract is recorded as Unknown, counted apart from Rejected, and the Strategy stops with the reason, telling the user to check the statement on Deriv.
- **Stake.** The Base Stake; with Win Compounding, the previous Stake plus the last win's profit, back to the Base Stake after a loss or a rejection. Stakes are rounded down to the currency's cents before buying.
- **Loss Limit.** Optional, with a checkbox; default 10× the Base Stake. The Strategy stops once the Strategy Run's net profit is −Loss Limit or less, after the Contract that crossed it settles.
- **Automatic stops**: Trade Mode off, Symbol switched, Feed Status not live, Loss Limit reached, window closed. A Contract already bought is still followed to its result and recorded.
- **Records.** Each settled or rejected Contract becomes one record: bought at, settled at, Account id, Account kind (Demo/Real), Symbol, Contract type, digit, Duration, Stake, payout, profit, result (Won/Lost/Rejected), Deriv's contract id, Deriv's reason for a rejection. Records go to the window's list, to the log, and to the CSV writer.
- **CSV writer.** One file per local day in the app's local data folder beside the logs (a `trades` folder; per-day files named `contracts-YYYY-MM-DD.csv`). It writes a header when it creates the file, appends one row per record and flushes it at once, and uses invariant formatting (dot decimals, ISO 8601 times) with standard CSV quoting. Writing failures are logged and never stop the Strategy. It sits behind a small recorder interface so the view model is tested without files.
- **Settings.** Contract type, Base Stake, Win Compounding, Duration, Minimum Absence, Waiting Time (value and unit), Loss Limit (value and on/off) are kept in the app's local preferences through the existing settings store. Nothing about a Login is stored (ADR 0004).
- **UI.** A Strategy window (one at a time, from a new bar button and a right-click menu item), with the settings, a Differs/Matches toggle, Start/Stop, the Active Account badge, the state line, the statistics, the Contract list (newest first) and an Open folder button. Start is enabled only while Trade Mode is on and the settings are valid.
- **Glossary.** The terms Contract, Stake, Base Stake, Duration, Least Frequent Digit, Double, Strategy, Win Compounding, Waiting Time, Loss Limit and Strategy Run are already in GLOSSARY.md; code and UI use them.

## Testing Decisions

- **What a good test is here:** it drives the feature from outside (live Ticks in, a fake clock advanced, Deriv's answers scripted) and checks what the user or Deriv would see (Contracts requested, stakes, states, stop reasons, records). It does not check private fields or call order inside a class.
- **Main seam: the Strategy view model**, with the bar's fake tick feed, a fake trading gateway and trade connection, and a fake clock. It covers:
  - the trigger rule: Least Frequent Digit, tie-break, Double required, no fallback, first matching Tick;
  - one Contract at a time; the Waiting Time counted from settlement; the first Contract without waiting;
  - Win Compounding growth and the reset after a loss; cent rounding;
  - every automatic stop, with its reason; a bought Contract still recorded after a stop;
  - a rejected buy: recorded, not stopping, Waiting Time restarted;
  - the Loss Limit on and off, counted net;
  - statistics and the records handed to the recorder;
  - Differs/Matches choosing the Contract type only.
  - Prior art: the Trade Mode tests and the bar view model tests.
- **Deriv seam: the trade connection**, through the existing gateway tests with the fake WebSocket transport. It checks the request shapes (proposal fields, buy by proposal id with the ask price, the open-contract subscription), the settlement read from the open-contract updates, a refused buy reported as a rejection, and a refused Login still ending the connection. Prior art: the existing trading gateway tests and the Deriv parser tests.
- **CSV format:** one test of the writer against a temporary folder (header once, one row per record, invariant formatting, quoting, a new file per day). Prior art: the rolling log file tests.

## Out of Scope

- Other strategies, other Contract types (Over/Under, Even/Odd, Rise/Fall), or choosing a digit other than the Least Frequent Digit.
- More than one Contract open at a time, or more than one Symbol traded at once.
- Selling a Contract before it settles.
- Martingale or any Stake increase after a loss.
- Backtesting the Strategy on the Day History (the Backtest window replays the collected days instead; see its addendum).
- Keeping the Strategy Run's statistics between app runs (beyond the CSV), and charts of results.
- Starting the Strategy automatically when the app or Trade Mode starts.
- The browser Login with an OAuth app registration; the Strategy works with any Login, including a pasted Personal Access Token.

## Addendum: the Digit Drought Strategy

A second **Strategy**, chosen in a combo box next to the existing one, now named the **Double Strategy**. Only one runs at a time, and the choice can't change during a **Strategy Run**.

- **Trigger.** On every live **Tick**, once the **Waiting Time** has passed and no **Contract** is open, it takes the **Least Frequent Digit** over the newest **Timeline Length** **Ticks**. It buys on that digit at once, unless the digit is a **Jump Landing**. In that case it waits for the next **Tick**, with no fallback to another digit. It doesn't use the **Double** or the **Minimum Absence**.
- **Jump Landing.** From the newest **Last Digit** L, with the **Jump Volatility**'s rounded upward average U and downward average D at the Strategy's own **Average Period**, the Jump Landings are L + U and L + D. A landing past 0 or 9 doesn't exist. The averages are computed over all **Ticks** the bar holds, as in the Jump Volatility view.
- **Same rule for Differs and Matches.** Both contract types avoid a Jump Landing, as the user decided.
- **Settings.** The **Average Period** (3/5/10/20, default 5) is shown only for this Strategy, and the **Minimum Absence** only for the Double Strategy. The Strategy and the Average Period are remembered with the other settings. Everything else is shared: stake, compounding, Duration, Waiting Time, Loss Limit, automatic stops, statistics and records.
- **Records.** Each record names its Strategy ("Double" or "Digit Drought") in the window, the log and a new `strategy` CSV column. A day's file with the older header is left alone, and records continue in `contracts-YYYY-MM-DD-v2.csv`.

## Addendum: the Over/Under Strategy

A third **Strategy**, "Over/Under" in the combo box. It buys Over/Under **Contracts**, which the Differs/Matches choice doesn't cover, so that toggle is hidden while it is selected.

- **Trigger.** On every live **Tick**, once the **Waiting Time** has passed and no Contract is open, it counts the digits over the newest **Timeline Length** **Ticks**. If 0, 1 and 2 are each less frequent than every one of 3–9, it buys **Over 2**, which wins when the final digit is 3–9. If 7, 8 and 9 are each less frequent than every one of 0–6, it buys **Under 7**, which wins on 0–6. A tie with any other digit buys nothing, so the two can't both hold. The Tick's own **Last Digit** doesn't matter.
- **Deriv.** Over and Under are sent as DIGITOVER and DIGITUNDER, with 2 or 7 as the barrier. Every contract type is mapped explicitly; an unknown one is refused, never bought as another type.
- **Shared.** The Strategy uses the same stake, compounding, Duration, Waiting Time, Loss Limit, stops, feed pause, statistics and records as the others. Records show "Over 2 · 1t" and, in the CSV, `Over,2` or `Under,7` under the strategy "Over/Under". The choice is remembered.
- **Feed pause.** The bar now marks the feed live again before it announces a new Tick. Otherwise the first Tick after a quiet spell would be skipped by every Strategy.

## Addendum: the Model Strategy

A fourth **Strategy**, "Model" in the combo box, specified in docs/specs/model-strategy.md. In short:
- **Trigger.** On every live **Tick**, it asks the chosen model of the digit study for each digit's probability, given the features of the bar's **Ticks** up to that one. It buys the priced **Contract** with the best expected profit, if that is at least the **Minimum Edge** of the Stake.
- **Prices.** Prices come from the study's payout table (`payouts-{symbol}.csv` in the research folder); a **Contract** it doesn't price is never bought.
- **Choices.** The Differs/Matches toggle is hidden. A Model picker lists the models for the Volatility index and **Duration**, and the Duration choices shrink to those the models cover. The model and the **Minimum Edge** (default 1%, from 0% to 50%) are remembered.
- **Demo lock.** A model that the study doesn't trust can't start on a Real **Account**. If it failed the gate, the message is "Demo only: this model has not beaten the Break-even Rate". If it passed the gate but a simpler model's test log-loss was as low, the message is "Demo only: a simpler model did as well as this one".
- **Shared.** Everything else is shared with the other Strategies. Records name the strategy "Model", and each buy logs the chosen outcome's probability and the expected profit.

## Addendum: the Backtest window

A **Backtest** window, opened from a bar button (↺) and the right-click menu, replays any of the five **Strategies** over the **Ticks** the digit study collected (`digitstudy collect`, in the research folder beside the logs). It lifts "Backtesting the Strategy" from Out of Scope, on the collected days rather than the Day History.

- **Rules.** The Double, Digit Drought and Over/Under trigger rules live in `StrategyRules` (Core), which both the live Strategy and the Backtest call; the Model Strategy's choice is `ContractChoices.Best` as before. Each **Tick** is judged on its own 1000-**Tick** Window, never a later **Tick**.
- **Replay** (`Backtester`, as research/src/digitstudy/backtest.py): one **Contract** at a time, bought on a **Tick** and settled on the **Last Digit** of the **Tick** ending its **Duration**; the **Waiting Time** counts from that **Tick**'s **Quote Time** and may be 0 to judge the rule alone. A **Contract** a gap falls within (an interval longer than the median spacing) holds the next one back but isn't counted. Nothing is bought before 1000 **Ticks** fill the window; the day before the From day, when collected, fills it. On the collected R_100 **Ticks** it gives the digit study's own counts.
- **Settings.** The days (From/To, UTC), the **Strategy**, Differs/Matches, **Duration**, **Timeline Length**, **Minimum Absence**, **Average Period**, model and **Minimum Edge**, **Waiting Time**, **Base Stake**, **Win Compounding** and **Loss Limit**. The window starts from the Strategy window's remembered settings and the bar's **Timeline Length**, and remembers none of its own.
- **Runs.** Run replays the chosen **Strategy**; Run all replays Double and Digit Drought (with the chosen contract type), Over/Under and every model of the index at the **Duration**. Each run is a row: **Contracts**, wins, win rate, the average **Break-even Rate** of the priced **Contracts**, the edge in percentage points, the one-sided binomial p-value (as the study's gate), net profit and the largest drawdown, with notes (unpriced, left out, a **Loss Limit** stop, a failure). Selecting a row shows its days. Save CSV writes its **Contracts** to `backtests/` in the research folder.
- **Prices.** From the study's payout table (`payouts-{symbol}.csv`). A **Contract** without a price counts in the win rate, not in the profit or the **Break-even Rate**; the window says how many are priced and how to price the rest.
- **Threads.** Loading and replaying run off the UI thread, with progress and Cancel; closing the window cancels a run and frees the models after it.

## Addendum: the Low Frequency Strategy

A fifth **Strategy**, "Low Frequency" in the combo box, decided with the user on 2026-12-24. It buys at most one Differs **Contract** per **Trading Block**, at a random moment, if the **Least Frequent Digit** is rare enough.

- **Trading Blocks.** The UTC day has three: 00–08, 08–16 and 16–24. At most one **Contract** is bought in each, counted by the block it was bought in. The blocks replace the **Waiting Time**, which is hidden for this Strategy.
- **Random moment.** For each block a moment is drawn uniformly over it. When Start is pressed mid-block, the moment is drawn over what is left of that block. Before the moment nothing is bought.
- **Trigger.** From the moment on, on every live **Tick** while no **Contract** is open, it takes the **Least Frequent Digit** (smallest on a tie) over the newest **Timeline Length** **Ticks**, including that **Tick**, as the Digit Drought Strategy does. If its **Digit Frequency** is at or below the **Frequency Threshold**, it buys Differs on that digit. Otherwise it waits for the next **Tick**. If the block ends first, it buys nothing in that block.
- **Frequency Threshold.** One per **Timeline Length**, editable, with the user's defaults: 50 → 5.2%, 100 → 5.5%, 250 → 6.5%, 500 → 6.8%, 750 → 7%, 1000 → 7.5%. "At or below" counts whole **Ticks**: 75 of 1000 (7.5%) triggers.
- **Timeline Length.** The Strategy has its own (50–1000), not the bar's, so it can be set independently and backtested the same way.
- **Contract.** Differs only, so the Differs/Matches toggle is hidden.
- **Rejected buy.** A rejection uses up the block. The next chance is the next block's random moment.
- **Shared.** Base Stake, Win Compounding, Duration, Loss Limit, automatic stops, statistics and records work as for the other Strategies. Records name the strategy "Low Frequency". The Timeline Length and the thresholds are remembered with the other settings.
- **Backtest.** The Backtest window replays it: the blocks come from the **Ticks**' **Quote Times** and the random moments from a Seed setting (default 1). The same seed gives the same moments and the same result. Run all includes it.
- **What to expect.** On random digits most **Ticks** qualify at short **Timeline Lengths** (about 76% at 50 **Ticks**, 29% at 250, 4% at 1000), so a block is rarely skipped and the trade comes soon after its moment. One **Contract** per block makes about 90 a month, far below the 10,000 per period the study's gate needs, so a Backtest can't show an edge with confidence. Differs on the Least Frequent Digit won 89.8% in the R_100 Backtest of the Digit Drought Strategy, against a **Break-even Rate** of 91.74%.

## Further Notes

- The Strategy spends real money when the Active Account is a Real Account. It should first be run on the Demo Account, and the window always shows which Account is in use.
- The response field names of proposal, buy and the open-contract updates, Deriv's allowed Duration range for digit Contracts and the minimum Stake are not in the docs' prose. They come from Deriv's schemas and a first Demo run, and the code logs the field names it receives so they can be confirmed, as it already does for the account list.
- A Differs win pays about 8.7% of the Stake while a loss costs the whole Stake, so roughly 11 or more wins are needed per loss to break even. The statistics and the CSV exist to measure whether the pattern clears that bar.
