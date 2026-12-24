# Last Digit Observation

A desktop bar that watches a Deriv synthetic market and shows how often each last digit has appeared recently, to support digit **Contracts** (Matches/Differs, Over/Under), and in **Trade Mode** can buy them by a **Strategy**. Observation needs no **Login**; only **Trade Mode** does.

## Market data

**Symbol**:
The Deriv market being observed, such as R_100 (Volatility 100 Index). Exactly one **Symbol** is observed at a time.
_Avoid_: Market, instrument, asset

**Pip Size**:
The fixed number of decimal places a **Symbol**'s quotes are written with.
_Avoid_: Precision, decimals

**Tick**:
One price quote for the observed **Symbol** at a point in time. A **Tick** is identified by its **Quote Time**: two quotes with the same **Quote Time** are the same **Tick**.

**Quote Time**:
The time Deriv stamps on a **Tick**, which is when the price happened rather than when it was received. **Ticks** are always ordered by **Quote Time**.
_Avoid_: Timestamp, epoch, received time
_Avoid_: Price, quote, candle

**Last Digit**:
The final digit of a **Tick**'s quote when it is written with exactly **Pip Size** decimal places, so trailing zeros count (with a Pip Size of 2, 1234.55 → 5 and 1234.5 → 1234.50 → 0).
_Avoid_: Final digit, end digit

## Observation

**Tick Window**:
The most recent 1000 **Ticks** of the observed **Symbol**. It is filled from history when observation starts, and each new **Tick** pushes out the oldest one.
_Avoid_: Buffer, history, sample

**Digit Frequency**:
The share of the most recent **Ticks**, as many as the **Timeline Length**, whose **Last Digit** is a given digit, shown as a percentage.
_Avoid_: Probability, odds, rate

**Selected Digit**:
The one digit (0–9) whose occurrences the **Timeline** currently shows.
_Avoid_: Active digit, chosen digit

**Timeline**:
A line across the most recent **Ticks** of the **Tick Window**, as many as the **Timeline Length**, from oldest to newest, with a mark wherever a **Tick**'s **Last Digit** is the **Selected Digit**.
_Avoid_: Chart, history bar, strip

**Timeline Length**:
How many of the most recent **Ticks** the **Timeline** shows and the **Digit Frequencies** are counted over: 50, 100, 250, 500, 750 or 1000.
_Avoid_: Span, zoom, range, period

**Least Frequent Digit**:
The digit with the lowest **Digit Frequency** over the **Timeline Length**; when digits tie, the smallest of them.
_Avoid_: Lowest digit, rarest digit, cold digit

**Double**:
Two consecutive **Ticks** with the same **Last Digit**, such as …3, 7, 7, 2….
_Avoid_: Pair, repeat, twin

**Minimum Absence**:
How many **Ticks** right before the triggering **Tick** must not end in the **Strategy**'s digit: 5 to 10.
_Avoid_: Gap, cooldown, quiet period

**Digit Timelines**:
A separate view with one **Timeline** for each digit 0–9, over the same **Ticks** and **Timeline Length**, so every **Tick** marks exactly one of the ten lines.
_Avoid_: Overview, board, grid, all timelines

**Day History**:
The **Ticks** of the observed **Symbol** from the last 24 hours, downloaded from Deriv when the **Frequency History** opens and kept current by live **Ticks** only while it stays open. Unlike the **Tick Window**, it is not limited to 1000 **Ticks**.
_Avoid_: Full history, archive, day buffer

**Frequency History**:
A separate view of the **Digit Frequency** of every digit 0–9, minute by minute, over the **Day History**: each minute's value is counted over the **Timeline Length** **Ticks** ending at that minute's last **Tick**, so it is recomputed whenever the **Timeline Length** changes. The **Selected Digit**'s line is emphasised.
_Avoid_: Frequency chart, percentage graph, history window

**Digit Jump**:
A **Tick**'s **Last Digit** minus the previous **Tick**'s, from −9 to +9: 2 → 5 is a jump of +3, 5 → 3 a jump of −2, and a repeated digit a jump of 0.
_Avoid_: Step, move, delta, change

**Average Period**:
How many of the newest **Digit Jumps** of each direction the **Jump Volatility** averages: 3, 5, 10 or 20, starting at 5. The **Jump Volatility** view and the **Digit Drought Strategy** each have their own.
_Avoid_: Window, lookback, smoothing

**Jump Volatility**:
A separate view, over the same **Ticks** and **Timeline Length** as the **Timeline**, of two lines around zero at every **Tick**: above, the average of the newest **Average Period** **Digit Jumps** that are 0 or more; below, the average of the newest **Average Period** **Digit Jumps** that are 0 or less. A jump of 0 counts in both. Both averages are rounded to the nearest whole number, halves away from zero.
_Avoid_: Volatility indicator, jump chart, ATR

**Feed Status**:
Whether **Ticks** are currently arriving from Deriv: live, waiting (connecting, loading, or quiet for too long), or down.
_Avoid_: Connection state, health

## Trading

**Trade Mode**:
The state, switched on and off from the bar, in which the app acts on one of the user's **Accounts**. Switching it on requires a **Login**; if that fails or is cancelled, Trade Mode stays off. Observation is the same whether Trade Mode is on or off.
_Avoid_: Live mode, trading mode, armed

**Login**:
The user's permission, given by signing in to Deriv, for the app to act on their **Accounts**. It lasts until the app exits or Deriv expires it, and is never stored.
_Avoid_: Session, token, credentials, auth

**Account**:
One of the logged-in user's Deriv options trading accounts: a **Demo Account** (virtual money) or a **Real Account** (real money).
_Avoid_: Wallet, profile, login ID

**Active Account**:
The one **Account**, chosen when **Trade Mode** is switched on, that Trade Mode acts on.
_Avoid_: Current account, selected account

**Contract**:
One digit bet bought on the **Active Account**: a **Stake** on whether the **Last Digit** of the **Tick** that ends its **Duration** equals (Matches), differs from (Differs), is above (Over) or is below (Under) a predicted digit. Deriv counts the **Duration** from the **Tick** after the purchase.
_Avoid_: Trade, bet, position, order

**Stake**:
The money paid for one **Contract**. A won Differs **Contract** returns the **Stake** plus about 8.7% of it, a won Matches **Contract** about nine times it; a lost one returns nothing.
_Avoid_: Amount, bet size, price

**Duration**:
How many **Ticks** a **Contract** runs: 1 to 10.
_Avoid_: Expiry, expiration time, length

**Strategy**:
A rule for buying **Contracts** automatically in **Trade Mode**, one at a time, once the **Waiting Time** has passed. Only one **Strategy** runs at a time.
_Avoid_: Bot, auto-trader, algorithm, system

**Double Strategy**:
The **Strategy** in which the first live **Tick** whose **Last Digit** is the **Least Frequent Digit**, while that digit has at least one **Double** and has been absent for the **Minimum Absence**, triggers a Matches or Differs **Contract** (the user's choice) on that digit. The digit, the **Double** and the absence are judged on the **Timeline Length** of **Ticks** before the triggering one.
_Avoid_: First strategy, original strategy, pattern strategy

**Digit Drought Strategy**:
The **Strategy** in which every live **Tick** triggers a Matches or Differs **Contract** (the user's choice) on the **Least Frequent Digit** over the **Timeline Length**, unless that digit is a **Jump Landing**; then it waits for the next **Tick**.
_Avoid_: Draught strategy, jump strategy, second strategy

**Jump Landing**:
A digit that a **Digit Jump** of exactly the **Jump Volatility**'s upward or downward average, at the **Strategy**'s **Average Period**, would reach from the newest **Last Digit**. There are at most two, and none past 0 or 9.
_Avoid_: Target digit, landing spot, blocked digit

**Over/Under Strategy**:
The **Strategy** that buys Over 2 when 0, 1 and 2 are each less frequent than every other digit over the **Timeline Length**, and Under 7 when 7, 8 and 9 are; a tie with another digit buys nothing. It triggers on the first live **Tick** where either holds, whatever that **Tick**'s **Last Digit**.
_Avoid_: Barrier strategy, high/low strategy

**Low Frequency Strategy**:
The **Strategy** that buys at most one Differs **Contract** per **Trading Block**: from a random moment in the block on, the first live **Tick** at which the **Least Frequent Digit**'s **Digit Frequency** is at or below the **Frequency Threshold** triggers a Differs **Contract** on that digit. A block without such a **Tick** passes without a **Contract**.
_Avoid_: Rare digit strategy, eight-hour strategy, random strategy

**Trading Block**:
One of the three 8-hour periods of a UTC day (00–08, 08–16, 16–24) in which the **Low Frequency Strategy** buys at most one **Contract**.
_Avoid_: Slot, session, window, shift

**Frequency Threshold**:
The **Digit Frequency** at or below which the **Least Frequent Digit** triggers the **Low Frequency Strategy**, set per **Timeline Length**: by default 5.2% for 50 **Ticks**, 5.5% for 100, 6.5% for 250, 6.8% for 500, 7% for 750 and 7.5% for 1000.
_Avoid_: Cut-off, limit, trigger level

**Base Stake**:
The **Stake** the user sets for the **Strategy**. With **Win Compounding** the **Stake** grows from it; otherwise every **Contract** uses it.
_Avoid_: Initial amount, unit

**Win Compounding**:
The **Strategy** option that adds each won **Contract**'s profit to the next **Stake**, and goes back to the **Base Stake** after a loss.
_Avoid_: Martingale, progression, reinvesting

**Waiting Time**:
How long after a **Contract** settles the **Strategy** waits before the next one may be triggered: from minutes to hours.
_Avoid_: Cooldown, interval, delay, repeat time

**Loss Limit**:
The net loss of a **Strategy Run** at which the **Strategy** stops itself. It can be switched off, for testing.
_Avoid_: Stop loss, max drawdown

**Model Strategy**:
The **Strategy** that buys whichever **Contract** a trained model gives the highest expected profit, if that profit is clearly positive. It trades only on a **Demo Account** until its model has beaten the **Break-even Rate** on **Ticks** it was not trained on.
_Avoid_: AI strategy, ML bot, neural strategy

**Minimum Edge**:
The expected profit, as a share of the **Stake**, that the **Model Strategy** requires before it buys: 1% unless the user changes it.
_Avoid_: Margin, threshold, confidence

**Break-even Rate**:
The share of **Contracts** of one type that must win for their wins to pay for their losses: for a payout P per 1.00 of **Stake**, 1/P (about 92% for Differs, which pays about 1.09).
_Avoid_: Target win rate, threshold, edge

**Backtest**:
A **Strategy** replayed, with its own rules and the user's settings, over **Ticks** the digit study collected, in a separate view: one **Contract** at a time, the **Waiting Time** counted from the **Tick** that settled the previous one, each **Contract** priced from the payout table. Nothing is bought and no **Login** is needed. A **Contract** a gap in the **Ticks** falls within is left out.
_Avoid_: Simulation, paper trading, replay

**Strategy Run**:
The **Strategy** from Start until it is stopped, by the user or by itself; its **Contracts** are tracked as wins and losses.
_Avoid_: Session, campaign, batch
