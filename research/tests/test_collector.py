"""The collector, driven through a fake Deriv connection (seam 1 of docs/specs/model-strategy.md)."""

import csv
from datetime import date, datetime, timezone
from decimal import Decimal

import pytest

from digitstudy.cli import collect_with_retries
from digitstudy.collector import DayStore, collect, default_root, period
from fake_deriv import ConnectionLost, FakeDeriv, every_two_seconds

TODAY = date(2026, 12, 22)


def day_start(day: date) -> int:
    """The Quote Time (Unix seconds) of the day's first instant, UTC; written out, not computed like the collector."""
    return int(datetime(day.year, day.month, day.day, tzinfo=timezone.utc).timestamp())


def saved_rows(root, day: date) -> list[dict]:
    with (root / "R_100" / f"ticks-{day:%Y-%m-%d}.csv").open(newline="", encoding="utf-8") as file:
        return list(csv.DictReader(file))


def three_days() -> list[tuple[int, Decimal]]:
    return every_two_seconds(day_start(date(2026, 12, 19)), day_start(TODAY) - 2)


async def test_each_day_of_the_period_is_downloaded_and_saved_with_its_last_digits(tmp_path):
    # A tick every 2 s: 43,200 a day, 900 per half hour. A 500-tick page forces the collector to ask again for the part
    # of each half hour that a full page left out.
    deriv = FakeDeriv(three_days(), page_size=500)

    await collect(deriv, symbol="R_100", days=3, today=TODAY, root=tmp_path, page_size=500)

    for day in [date(2026, 12, 19), date(2026, 12, 20), date(2026, 12, 21)]:
        rows = saved_rows(tmp_path, day)
        assert len(rows) == 43_200
        assert rows[0] == {"quote_time": str(day_start(day)), "quote": "1000.00", "last_digit": "0"}
        assert (rows[1]["quote"], rows[1]["last_digit"]) == ("1000.01", "1")


def test_the_period_is_the_complete_UTC_days_before_today():
    days = period(30, TODAY)

    assert (len(days), days[0], days[-1]) == (30, date(2026, 11, 22), date(2026, 12, 21))


async def test_an_interrupted_run_resumes_with_the_first_unfinished_day(tmp_path):
    # 96 requests a day at a 500-tick page: the drop comes during the second day downloaded (Dec 20; newest first).
    dropping = FakeDeriv(three_days(), page_size=500, fail_after=120)

    with pytest.raises(ConnectionLost):
        await collect(dropping, symbol="R_100", days=3, today=TODAY, root=tmp_path, page_size=500)
    store = DayStore(tmp_path, "R_100")
    assert store.path(date(2026, 12, 21)).exists()
    assert not store.path(date(2026, 12, 20)).exists()                 # no half-written day

    resumed = FakeDeriv(three_days(), page_size=500)
    await collect(resumed, symbol="R_100", days=3, today=TODAY, root=tmp_path, page_size=500)

    asked_days = {datetime.fromtimestamp(r["start"], timezone.utc).date() for r in resumed.requests}
    assert asked_days == {date(2026, 12, 19), date(2026, 12, 20)}       # Dec 21 is not downloaded again
    for day in [date(2026, 12, 19), date(2026, 12, 20), date(2026, 12, 21)]:
        assert len(saved_rows(tmp_path, day)) == 43_200


async def test_the_command_reconnects_after_a_drop_and_finishes_the_period(tmp_path):
    connections = [FakeDeriv(three_days(), page_size=500, fail_after=120), FakeDeriv(three_days(), page_size=500)]
    waits: list[float] = []

    async def wait(seconds: float) -> None:
        waits.append(seconds)

    summary = await collect_with_retries(lambda: connections.pop(0), symbol="R_100", days=3, today=TODAY,
                                         root=tmp_path, page_size=500, sleep=wait)

    assert summary.tick_count == 3 * 43_200 and summary.missing_days == []
    assert waits == [1]                                                 # one pause, then it resumed


async def test_the_summary_lists_the_period_the_ticks_and_any_gaps_and_duplicates(tmp_path):
    ticks = every_two_seconds(day_start(date(2026, 12, 20)), day_start(TODAY) - 2)
    one_am = day_start(date(2026, 12, 20)) + 3600
    ticks = [t for t in ticks if not one_am < t[0] < one_am + 60]        # one minute missing: 29 ticks
    two_am = one_am + 3600
    ticks = [t for t in ticks if t[0] != two_am + 2]                     # a single missing tick: a 4 s interval
    duplicate = ticks[1000]
    ticks.append(duplicate)                                              # the same tick sent twice
    deriv = FakeDeriv(ticks, page_size=500)

    summary = await collect(deriv, symbol="R_100", days=2, today=TODAY, root=tmp_path, page_size=500)

    assert (summary.first_day, summary.last_day) == (date(2026, 12, 20), date(2026, 12, 21))
    assert summary.tick_count == 2 * 43_200 - 30
    assert [(g.before, g.after) for g in summary.gaps] == [(one_am, one_am + 60), (two_am, two_am + 4)]
    assert summary.duplicates == [duplicate[0]]
    assert len(saved_rows(tmp_path, date(2026, 12, 20))) == 43_200 - 30  # the duplicate is kept once
    text = (tmp_path / "R_100" / "summary.md").read_text(encoding="utf-8")
    assert "2026-12-20" in text and "86,370" in text and "01:00:00" in text


async def test_ticks_missing_at_the_start_or_end_of_the_period_are_gaps_too(tmp_path):
    first, end = day_start(date(2026, 12, 21)), day_start(TODAY)
    ticks = every_two_seconds(first + 600, end - 600)                    # ten minutes missing at each end
    deriv = FakeDeriv(ticks)

    summary = await collect(deriv, symbol="R_100", days=1, today=TODAY, root=tmp_path)

    assert [(g.before, g.after) for g in summary.gaps] == [(first, first + 600), (end - 600, end)]


async def test_quotes_and_last_digits_follow_the_pip_size_Deriv_sends(tmp_path):
    start = day_start(date(2026, 12, 21))
    # Deriv sends JSON numbers, so a quote ending in zero loses it: 1234.5670 arrives as 1234.567.
    deriv = FakeDeriv([(start, Decimal("1234.567")), (start + 2, Decimal("1234.5673"))], pip_size=4)

    await collect(deriv, symbol="R_100", days=1, today=TODAY, root=tmp_path)

    rows = saved_rows(tmp_path, date(2026, 12, 21))
    assert [(r["quote"], r["last_digit"]) for r in rows] == [("1234.5670", "0"), ("1234.5673", "3")]


async def test_a_quote_with_more_places_than_the_pip_size_rounds_halves_away_from_zero_like_the_bar(tmp_path):
    start = day_start(date(2026, 12, 21))
    deriv = FakeDeriv([(start, Decimal("100.125")), (start + 2, Decimal("100.135"))])   # pip size 2

    await collect(deriv, symbol="R_100", days=1, today=TODAY, root=tmp_path)

    rows = saved_rows(tmp_path, date(2026, 12, 21))
    assert [(r["quote"], r["last_digit"]) for r in rows] == [("100.13", "3"), ("100.14", "4")]


async def test_nothing_is_written_outside_the_given_folder_and_the_default_folder_is_local_app_data(tmp_path, monkeypatch):
    monkeypatch.setenv("LOCALAPPDATA", str(tmp_path / "appdata"))
    assert default_root() == tmp_path / "appdata" / "LastDigit" / "research"

    root = tmp_path / "data"
    deriv = FakeDeriv(every_two_seconds(day_start(date(2026, 12, 21)), day_start(TODAY) - 2))
    await collect(deriv, symbol="R_100", days=1, today=TODAY, root=root)

    written = {p.relative_to(tmp_path).parts[0] for p in tmp_path.rglob("*") if p.is_file()}
    assert written == {"data"}
