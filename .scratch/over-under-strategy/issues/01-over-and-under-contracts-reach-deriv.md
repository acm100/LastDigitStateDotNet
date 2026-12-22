# 01: Over and Under Contracts reach Deriv correctly

**What to build:** A **Contract** can now be Over or Under as well as Matches or Differs (see GLOSSARY.md). When one is bought, Deriv receives it as an Over contract (DIGITOVER) or an Under contract (DIGITUNDER), with the predicted digit as the barrier. Today any contract type that is not Differs is bought as Matches. That fallback goes away: an unknown type is refused as Rejected, never silently bought as something else. The records then name the new types too. The Strategy window's list shows e.g. "Over 2 · 1t", and the daily CSV writes `Over` or `Under` in `contract_type` with the barrier in `digit`. The CSV header stays the same, so today's file simply continues. This is a prefactor: no Strategy buys Over or Under yet, and it is verified through the Deriv trade connection and the CSV writer.

**Blocked by:** None (can start immediately).

**Status:** ready-for-agent

- [ ] An Over Contract on digit 2 is proposed to Deriv with contract type DIGITOVER and barrier "2"; an Under Contract on 7 with DIGITUNDER and barrier "7" (tested through the fake transport, like the existing Differs/Matches contract tests).
- [ ] Differs and Matches are still proposed as DIGITDIFF and DIGITMATCH.
- [ ] No contract type falls back to Matches: each type is mapped explicitly.
- [ ] A record of an Over 2 Contract is written to the CSV as `...,Over,2,...` and an Under 7 as `...,Under,7,...`, under the unchanged header.
- [ ] The contract list shows "Over 2 · 1t" for such a record.
- [ ] The full test suite passes, and both the Windows and Linux heads build without new warnings.
