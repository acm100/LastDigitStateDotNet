"""The first report (ticket 03): the chance baseline over the collected Ticks, judged by the gate, in markdown."""

import json
import random
import re
from datetime import date
from decimal import Decimal

from digitstudy.collector import DAY_SECONDS, DayStore, Tick, utc_midnight
from digitstudy.models import Training
from digitstudy.payouts import OFFERED, Contract, build_table
from digitstudy.report import contracts_text, study_report

DAYS = [date(2026, 12, 1), date(2026, 12, 2)]
FAST = Training(epochs=1, most_rows=5_000)


def collected(root, symbol="R_100"):
    """Two collected days of uniformly random digits, a Tick every 2 s, as the collector leaves them."""
    store, rng = DayStore(root, symbol), random.Random(7)
    for day in DAYS:
        start = utc_midnight(day)
        store.write(day, [Tick(t, Decimal(f"1234.5{d}"), d)
                          for t, d in ((t, rng.randrange(10)) for t in range(start, start + DAY_SECONDS, 2))])
    store.record_finished({day: [] for day in DAYS})


def priced(root, tmp_path):
    """Every Contract priced near Deriv's prices, as if exported from the bar."""
    def payout(kind, digit):
        if kind == "Differs":
            return "1.09"
        if kind == "Matches":
            return "8.50"
        return f"{Decimal('0.95') / (Decimal(9 - digit if kind == 'Over' else digit) / 10):.2f}"
    rows = [f"{k},{d},{n},1.00,1.00,{payout(k, d)}," for k, d, n in OFFERED]
    (root / "payouts-export-R_100.csv").write_text(
        "contract_type,digit,duration,stake,ask_price,payout,refusal\n" + "\n".join(rows) + "\n", encoding="utf-8")
    build_table(trades_folder=tmp_path / "no-trades", root=root, symbol="R_100")


def test_the_study_report_states_its_verdict_plainly(tmp_path):
    root, reports = tmp_path / "private-data-folder", tmp_path / "reports"
    collected(root)
    priced(root, tmp_path)

    path = study_report(root=root, symbol="R_100", reports=reports, today=date(2026, 12, 22), training=FAST,
                        models=tmp_path / "models")

    assert path == reports / "2026-12-22-study-R_100.md"
    text = path.read_text(encoding="utf-8")
    assert "**Verdict: no edge found.**" in text
    assert "2026-12-01 to 2026-12-02" in text and "86,400 Ticks" in text
    assert "payouts-R_100.csv" in text                                     # names the payout table it used
    assert "| Differs | 1 | 91.74% |" in text                              # a Break-even Rate, 1 / 1.09
    for duration in (1, 2):
        assert f"Duration {duration}" in text
    # Without the Minimum Edge chance buys Differs every Tick and wins about 90%, below its 91.74% Break-even Rate.
    chance = text[text.index("### Chance baseline"):text.index("### Double Strategy")]
    win_rates = [float(rate) for rate in re.findall(r"\| ([\d.]+)% \| 91\.74% \|", chance)]
    assert len(win_rates) == 6 and all(89 < rate < 91 for rate in win_rates)


def test_the_report_holds_no_personal_data(tmp_path):
    root, reports = tmp_path / "private-data-folder", tmp_path / "reports"
    collected(root)
    priced(root, tmp_path)

    text = study_report(root=root, symbol="R_100", reports=reports, today=date(2026, 12, 22), training=FAST,
                        models=tmp_path / "models").read_text(
        encoding="utf-8")

    assert "private-data-folder" not in text and str(tmp_path) not in text
    assert "Users" not in text and "LOCALAPPDATA" not in text


def test_a_Duration_without_payouts_is_reported_as_not_judged_and_the_verdict_says_what_was_judged(tmp_path):
    root, reports = tmp_path / "private-data-folder", tmp_path / "reports"
    collected(root)
    rows = [f"Differs,{d},1,1.00,1.00,1.09," for d in range(10)]   # only Differs at Duration 1 is priced
    (root / "payouts-export-R_100.csv").write_text(
        "contract_type,digit,duration,stake,ask_price,payout,refusal\n" + "\n".join(rows) + "\n", encoding="utf-8")
    build_table(trades_folder=tmp_path / "no-trades", root=root, symbol="R_100")

    text = study_report(root=root, symbol="R_100", reports=reports, today=date(2026, 12, 22), training=FAST,
                        models=tmp_path / "models").read_text(
        encoding="utf-8")

    assert "**Not judged:** no payouts for this Duration yet." in text
    assert "Judged on the priced Contracts only: Differs at Duration 1." in text
    assert ("### Over/Under Strategy, Duration 1, Timeline Length 100, Waiting Time 1 minute\n\nBuys: Over 2 when 0–2 "
            "are the least frequent digits, Under 7 when 7–9 are.\n\n**Not judged:** no payout yet for") in text
    assert "**Not judged:**\n\n- Chance baseline, Duration 2: no payouts for this Duration yet.\n" in text


def test_each_Strategy_is_replayed_per_Duration_and_setting_with_its_win_rate_p_value_and_verdict(tmp_path):
    root, reports = tmp_path / "private-data-folder", tmp_path / "reports"
    collected(root)
    priced(root, tmp_path)

    text = study_report(root=root, symbol="R_100", reports=reports, today=date(2026, 12, 22), training=FAST,
                        models=tmp_path / "models").read_text(encoding="utf-8")

    for title in ("Double Strategy, Duration 1, Differs, Timeline Length 1000, Minimum Absence 5, Waiting Time 1 minute",
                  "Digit Drought Strategy, Duration 2, Matches, Timeline Length 1000, Average Period 20, Waiting Time 1 "
                  "minute",
                  "Over/Under Strategy, Duration 1, Timeline Length 100, Waiting Time 1 minute"):
        section = text[text.index(f"### {title}\n"):]
        section = section[:section.index("\n### ")]
        assert "**The gate:** failed." in section                         # random digits: no Strategy passes
        assert "| Test period | Simulated Contracts | Wins | Win rate | Break-even Rate | p-value | Passed |" in section
        assert "For reference, without the Waiting Time" in section
    assert "with a rule relaxed (see each section), none passed either." in text


def test_unpriced_Contracts_are_named_compactly():
    assert contracts_text({Contract("Matches", d, 1) for d in range(10)} | {Contract("Over", 2, 1)}) == "Matches 0–9, Over 2"
    assert contracts_text({Contract("Differs", 3, 2), Contract("Differs", 5, 2), Contract("Under", 7, 2)}) == (
        "Differs 3, Differs 5, Under 7")


def test_every_model_has_a_verdict_for_both_Durations_and_is_saved_for_the_bar(tmp_path):
    root, reports, models = tmp_path / "private-data-folder", tmp_path / "reports", tmp_path / "models"
    collected(root)
    priced(root, tmp_path)

    text = study_report(root=root, symbol="R_100", reports=reports, today=date(2026, 12, 22), training=FAST,
                        models=models).read_text(encoding="utf-8")

    for title in ("Frequency counts", "Logistic model on the features", "GRU over the last 100 digits"):
        for duration in (1, 2):
            section = text[text.index(f"### {title}, Duration {duration}\n"):]
            section = section[:section.index("\n### ")]
            assert "**The gate:** failed." in section                  # random digits: nothing to learn
            assert "**Test log-loss** per period" in section
            assert "**Lower test log-loss than every simpler model, in every period:** " in section
    saved = sorted(path.name for path in models.iterdir())
    assert saved == sorted(f"R_100-{d}t-{m}.{ext}" for d in (1, 2) for m in ("frequency", "logistic", "gru")
                           for ext in ("json", "onnx"))
    described = json.loads((models / "R_100-1t-gru.json").read_text(encoding="utf-8"))
    assert described["gate"]["passed"] is False and described["gate"]["judged"] is True
    assert len(described["gate"]["periods"]) == 3 and described["report"] == "2026-12-22-study-R_100.md"
