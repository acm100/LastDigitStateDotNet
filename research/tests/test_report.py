"""The first report (ticket 03): the chance baseline over the collected Ticks, judged by the gate, in markdown."""

import random
import re
from datetime import date
from decimal import Decimal

from digitstudy.collector import DAY_SECONDS, DayStore, Tick, utc_midnight
from digitstudy.payouts import OFFERED, build_table
from digitstudy.report import chance_baseline_report

DAYS = [date(2026, 12, 1), date(2026, 12, 2)]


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


def test_the_chance_baseline_report_states_its_verdict_plainly(tmp_path):
    root, reports = tmp_path / "private-data-folder", tmp_path / "reports"
    collected(root)
    priced(root, tmp_path)

    path = chance_baseline_report(root=root, symbol="R_100", reports=reports, today=date(2026, 12, 22))

    assert path == reports / "2026-12-22-chance-baseline-R_100.md"
    text = path.read_text(encoding="utf-8")
    assert "**Verdict: no edge found.**" in text
    assert "2026-12-01 to 2026-12-02" in text and "86,400 Ticks" in text
    assert "payouts-R_100.csv" in text                                     # names the payout table it used
    assert "| Differs | 1 | 91.74% |" in text                              # a Break-even Rate, 1 / 1.09
    for duration in (1, 2):
        assert f"Duration {duration}" in text
    # Without the Minimum Edge chance buys Differs every Tick and wins about 90%, below its 91.74% Break-even Rate.
    win_rates = [float(rate) for rate in re.findall(r"\| ([\d.]+)% \| 91\.74% \|", text)]
    assert len(win_rates) == 6 and all(89 < rate < 91 for rate in win_rates)


def test_the_report_holds_no_personal_data(tmp_path):
    root, reports = tmp_path / "private-data-folder", tmp_path / "reports"
    collected(root)
    priced(root, tmp_path)

    text = chance_baseline_report(root=root, symbol="R_100", reports=reports, today=date(2026, 12, 22)).read_text(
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

    text = chance_baseline_report(root=root, symbol="R_100", reports=reports, today=date(2026, 12, 22)).read_text(
        encoding="utf-8")

    assert "**Not judged:** no payouts for this Duration yet." in text
    assert "None of the 1 judged" in text and "Judged on the priced Contracts only: Differs at Duration 1." in text
    assert "**Not judged:** Chance baseline, Duration 2 (no payouts for this Duration yet)." in text
