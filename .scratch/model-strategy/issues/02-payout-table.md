# 02: Payout table

**What to build:** The study and the **Model Strategy** need Deriv's real payout for every digit **Contract**: each contract type (Differs, Matches, Over, Under), each predicted digit Deriv allows, and **Durations** 1 and 2. The payouts are kept as a payout table in the local app data research folder. They come from two sources:
- **Contract CSVs:** payouts already seen in the user's contract CSVs are used first.
- **The bar:** the rest come from a new "Export payout table" item on the bar's right-click menu. It is available only while **Trade Mode** is on a **Demo Account**. It asks Deriv for a price (a "proposal", without buying) for every combination (the study's merge prefers the contract CSVs' payouts, so pricing them all is simpler than asking the bar to read those CSVs) over the existing trading connection, so the **Login** is reused and no token ever reaches Python or a file. It respects Deriv's rate limit.

The study then merges both sources into one table and reports any combination still missing.

Spec: docs/specs/model-strategy.md (stories 7–9, "Payout table").

**Blocked by:** None (can start immediately).

**Status:** ready-for-agent

- [ ] The study reads the payouts in the contract CSVs (Won rows: payout per 1.00 of **Stake**) per contract type, predicted digit and **Duration**.
- [ ] "Export payout table" is offered only while **Trade Mode** is on a **Demo Account**, and writes a payout table file to the research folder.
- [ ] The export asks for a price for each combination without buying anything, and stays under Deriv's proposal rate limit.
- [ ] No token, OTP or WebSocket URL appears in the file or the log.
- [ ] The study's merged table names its sources and lists any combination still missing.
- [ ] Tested: the export through the trading connection's fake transport; the merge on sample CSVs and a sample exported table.
