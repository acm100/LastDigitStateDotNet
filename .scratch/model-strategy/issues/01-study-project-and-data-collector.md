# 01: Study project and data collector

**What to build:** The digit study gets its home: a Python project in its own folder of the repository (ADR 0005), with a pinned dependency list (PyTorch among them) and a pytest suite. Its first tool is a collector:
- It downloads 30 days of R_100 **Ticks** from Deriv's public **Tick** endpoint, with no **Login** and no token.
- It goes backwards in time in chunks, saving each chunk and a progress marker in a research folder in the user's local app data, beside the trades and outside the repository. An interrupted run resumes where it stopped.
- When done, it writes a data summary: the period covered, the number of **Ticks**, and any gaps or duplicate **Ticks** found.

Spec: docs/specs/model-strategy.md (stories 1–6, "Collector").

**Blocked by:** None (can start immediately).

**Status:** ready-for-agent

- [ ] The study project installs from its pinned dependency list and its pytest suite runs.
- [ ] Against a fake Deriv connection, the collector requests history in chunks back to the start of the 30-day period and saves each chunk.
- [ ] Interrupted after some chunks and run again, it continues from the progress marker without downloading saved chunks again.
- [ ] Gaps larger than the symbol's usual spacing and duplicate **Ticks** are found and listed in the data summary (tested with planted gaps and duplicates).
- [ ] Data, progress marker and summary are written under the local app data research folder; nothing is written inside the repository.
- [ ] Run for real, it collects about 30 days of R_100 (about 1.3 million **Ticks**).
