# 08: The Model Strategy

**What to build:** The **Model Strategy** as a fourth choice in the Strategy window.
- **What it shows:** the loaded model for the current Volatility index and **Duration** (1 or 2) and its gate result, or why none fits.
- **What it buys:** on every live **Tick** (after the **Waiting Time**, with no **Contract** open), it computes the shared features over the bar's **Ticks** and asks the model for the ten digit probabilities. It works out the expected profit of every digit **Contract** from the payout table: Differs and Matches on each digit, Over and Under on each allowed predicted digit. It buys the best one if its expected profit is at least the **Minimum Edge** of the **Stake**.
- **Minimum Edge:** a setting in the window, default 1%, between 0% and 50%, remembered.
- **Hidden toggle:** the Differs/Matches toggle is hidden.
- **Demo lock:** while the model has not passed the gate, Start is refused on a Real **Account** with "Demo only: this model has not beaten the Break-even Rate".
- **Shared rules:** everything else is shared with the other **Strategies**: **Base Stake**, **Win Compounding**, **Waiting Time**, **Loss Limit**, the automatic stops, the feed pause and the records (strategy "Model").
- **Log:** each buy logs the expected profit and the probability of the chosen outcome.

Spec: docs/specs/model-strategy.md (stories 31–44, "Model Strategy in the bar").

**Blocked by:** 02: Payout table; 07: Model loader in the bar.

**Status:** ready-for-agent

- [ ] With a fake model favouring one outcome, the highest expected-profit **Contract** is bought (contract type and predicted digit), using the payout table.
- [ ] Below the **Minimum Edge**, nothing is bought; the **Minimum Edge** is remembered.
- [ ] With an unpassed model and a Real **Account**, Start is refused with the Demo-only message; with a **Demo Account** it starts.
- [ ] The model is used only for its own Volatility index and **Duration**; otherwise the window says no model fits and Start is refused.
- [ ] **Waiting Time**, one **Contract** at a time and the **Loss Limit** behave as for the other **Strategies**.
- [ ] Records and the CSV name the **Model Strategy**; the log shows expected profit and probability per buy.
- [ ] All of the above are tested through the Strategy view model with a fake model (prior art: the other Strategies' tests).
