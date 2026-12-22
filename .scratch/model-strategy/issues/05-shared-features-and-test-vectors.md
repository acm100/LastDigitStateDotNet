# 05: Shared features and test vectors

**What to build:** The features a model sees, defined once and computed identically in the study (Python) and in the bar (C#), as ADR 0005 requires. The versioned feature set:
- **Digit Frequencies** over 50/100/250/1000 **Ticks**;
- **Double** counts;
- the absence length of each digit;
- the **Jump Volatility**'s upward and downward averages;
- recent price changes;
- the last ~100 digits.

Each is computed only from **Ticks** up to the newest one. A committed file of short **Tick** sequences with their expected feature values ("test vectors") is reproduced exactly by both test suites. Changing a feature bumps the feature version.

Spec: docs/specs/model-strategy.md (story 30, "Features", "Feature test vectors").

**Blocked by:** None (can start immediately).

**Status:** ready-for-agent

- [ ] The test vectors are hand-checked examples, not recomputed by either implementation.
- [ ] The Python features reproduce every test vector exactly (pytest).
- [ ] The C# features reproduce every test vector exactly (xUnit).
- [ ] No feature reads a **Tick** after the one it is computed for (a test with a later **Tick** changed leaves the features unchanged).
- [ ] The feature version is stated in one place in each language and in the test vector file.
