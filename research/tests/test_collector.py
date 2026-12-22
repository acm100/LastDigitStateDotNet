"""The collector, driven through a fake Deriv connection (seam 1 of docs/specs/model-strategy.md)."""

import csv
from datetime import date, datetime, timezone

import pytest

from digitstudy.collector import collect
from fake_deriv import ConnectionLost, FakeDeriv, every_two_seconds

TODAY = date(2026, 12, 22)


def epoch(day: date) -> int:
    return int(datetime(day.year, day.month, day.day, tzinfo=timezone.utc).timestamp())


def day_file(root, day: date):
    return root / "R_100" / f"ticks-{day:%Y-%m-%d}.csv"


async def test_each_day_of_the_period_is_downloaded_and_saved_with_its_last_digits(tmp_path):
    # Three days before today, a tick every 2 s: 43,200 a day, 900 per half hour. A 500-tick page forces the collector
    # to ask again for the part of each half hour that a full page left out.
    first, last = epoch(date(2026, 12, 19)), epoch(TODAY) - 2
    deriv = FakeDeriv(every_two_seconds(first, last), page_size=500)

    await collect(deriv, symbol="R_100", days=3, today=TODAY, root=tmp_path, page_size=500)

    for offset, day in enumerate([date(2026, 12, 19), date(2026, 12, 20), date(2026, 12, 21)]):
        rows = list(csv.DictReader(day_file(tmp_path, day).open()))
        assert len(rows) == 43_200
        assert rows[0] == {"time": str(epoch(day)), "quote": "1000.00", "last_digit": "0"}
        assert rows[1]["quote"] == "1000.01" and rows[1]["last_digit"] == "1"


async def test_an_interrupted_run_resumes_with_the_first_unfinished_day(tmp_path):
    first, last = epoch(date(2026, 12, 19)), epoch(TODAY) - 2
    ticks = every_two_seconds(first, last)
    # 96 requests a day at a 500-tick page: the drop comes during the second day downloaded (Dec 20; newest first).
    dropping = FakeDeriv(ticks, page_size=500, fail_after=120)

    with pytest.raises(ConnectionLost):
        await collect(dropping, symbol="R_100", days=3, today=TODAY, root=tmp_path, page_size=500)
    assert day_file(tmp_path, date(2026, 12, 21)).exists()
    assert not day_file(tmp_path, date(2026, 12, 20)).exists()       # no half-written day

    resumed = FakeDeriv(ticks, page_size=500)
    await collect(resumed, symbol="R_100", days=3, today=TODAY, root=tmp_path, page_size=500)

    asked_days = {datetime.fromtimestamp(r["start"], timezone.utc).date() for r in resumed.requests}
    assert asked_days == {date(2026, 12, 19), date(2026, 12, 20)}     # Dec 21 is not downloaded again
    for day in [date(2026, 12, 19), date(2026, 12, 20), date(2026, 12, 21)]:
        assert len(list(csv.DictReader(day_file(tmp_path, day).open()))) == 43_200


async def test_the_summary_lists_the_period_the_ticks_and_any_gaps_and_duplicates(tmp_path):
    first, last = epoch(date(2026, 12, 20)), epoch(TODAY) - 2
    ticks = every_two_seconds(first, last)
    gap_start = epoch(date(2026, 12, 20)) + 3600                       # 01:00:00 UTC
    ticks = [t for t in ticks if not gap_start < t[0] < gap_start + 60]   # one minute missing: 29 ticks
    duplicate = ticks[1000]
    ticks.append(duplicate)                                            # the same tick sent twice
    deriv = FakeDeriv(ticks, page_size=500)

    summary = await collect(deriv, symbol="R_100", days=2, today=TODAY, root=tmp_path, page_size=500)

    assert (summary.first_day, summary.last_day) == (date(2026, 12, 20), date(2026, 12, 21))
    assert summary.tick_count == 2 * 43_200 - 29
    assert summary.gaps == [(gap_start, gap_start + 60)]
    assert summary.duplicates == [duplicate[0]]
    saved = list(csv.DictReader(day_file(tmp_path, date(2026, 12, 20)).open()))
    assert len(saved) == 43_200 - 29                                   # the duplicate is kept once
    text = (tmp_path / "R_100" / "summary.md").read_text(encoding="utf-8")
    assert "2026-12-20" in text and "86,371" in text and "01:00:00" in text


async def test_quotes_and_last_digits_follow_the_pip_size_Deriv_sends(tmp_path):
    from decimal import Decimal

    start = epoch(date(2026, 12, 21))
    # Deriv sends JSON numbers, so a quote ending in zero loses it: 1234.5670 arrives as 1234.567.
    deriv = FakeDeriv([(start, Decimal("1234.567")), (start + 2, Decimal("1234.5673"))], pip_size=4)

    await collect(deriv, symbol="R_100", days=1, today=TODAY, root=tmp_path)

    rows = list(csv.DictReader(day_file(tmp_path, date(2026, 12, 21)).open()))
    assert [(r["quote"], r["last_digit"]) for r in rows] == [("1234.5670", "0"), ("1234.5673", "3")]


async def test_nothing_is_written_outside_the_given_folder_and_the_default_folder_is_local_app_data(tmp_path, monkeypatch):
    from digitstudy.collector import default_root

    monkeypatch.setenv("LOCALAPPDATA", str(tmp_path / "appdata"))
    assert default_root() == tmp_path / "appdata" / "LastDigit" / "research"

    root = tmp_path / "data"
    deriv = FakeDeriv(every_two_seconds(epoch(date(2026, 12, 21)), epoch(TODAY) - 2))
    await collect(deriv, symbol="R_100", days=1, today=TODAY, root=root)

    written = {p.relative_to(tmp_path).parts[0] for p in tmp_path.rglob("*") if p.is_file()}
    assert written == {"data"}
