# 02: The Over/Under Strategy

**What to build:** A third **Strategy**, the **Over/Under Strategy** (GLOSSARY.md), chosen as "Over/Under" in the Strategy window's dropdown next to Double and Digit Drought. On every live **Tick**, once the **Waiting Time** has passed and no **Contract** is open:
- It buys **Over 2** when 0, 1 and 2 are each strictly less frequent than every one of 3–9 over the **Timeline Length**.
- It buys **Under 7** when 7, 8 and 9 are each strictly less frequent than every one of 0–6.
- A tie with any other digit buys nothing. With this strict rule the two conditions can never hold together.
- The **Tick**'s own **Last Digit** doesn't matter: the first live Tick where a condition holds triggers the Contract.

The contract type follows from the condition, so the Differs/Matches toggle is hidden while this Strategy is selected. Everything else is shared with the other two Strategies: **Base Stake**, **Win Compounding**, **Duration** (1–10 ticks), Waiting Time, **Loss Limit**, one Contract at a time, the automatic stops, the one-minute pause on a quiet feed, the statistics, the contract list, the log and the CSV (strategy "Over/Under"). The Strategy choice is remembered with the other settings, and it can't change during a **Strategy Run**.

**Blocked by:** 01: Over and Under Contracts reach Deriv correctly.

**Status:** ready-for-agent

- [ ] "Over/Under" appears in the Strategy dropdown; choosing it hides the Differs/Matches toggle and the Double/Digit Drought-only settings.
- [ ] With 0, 1, 2 each rarer than every other digit over the Timeline Length, the next live Tick (any Last Digit) buys Over 2 with the current Stake and Duration.
- [ ] With 7, 8, 9 each rarer than every other digit, the next live Tick buys Under 7.
- [ ] A tie between one of the three and any other digit buys nothing.
- [ ] The Waiting Time, one-Contract-at-a-time rule, Loss Limit, Win Compounding and feed pause behave as for the other Strategies.
- [ ] Each record names the Over/Under Strategy, in the window, the log and the CSV.
- [ ] The choice of the Over/Under Strategy is remembered for the next Strategy window.
- [ ] All of the above are tested through the Strategy view model, driven by live ticks (prior art: the Double and Digit Drought Strategy tests).
- [ ] docs/specs/strategy.md gains a short section on the Over/Under Strategy.
- [ ] The full test suite passes, and both heads build without new warnings.
