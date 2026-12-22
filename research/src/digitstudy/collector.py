"""
Downloads past Ticks of one Volatility index from Deriv's public API, one UTC day at a time, into local files.

Deriv answers a ticks_history request with at most a page of the newest Ticks between `start` and `end` (inclusive), so
each day is asked for in half-hour windows, and a window whose answer comes back full is asked again for what lies
before its oldest Tick (as the bar does, src/LastDigit.Deriv/DerivTickHistory.cs). A finished day is written to its
own CSV file and recorded in a progress file, so an interrupted run resumes with the first unfinished day: the unit
of resumption is a day (about 48 requests), not a single request.
"""

from __future__ import annotations

import csv
import io
import json
import os
import statistics
from collections.abc import Awaitable
from dataclasses import dataclass
from datetime import date, datetime, timedelta, timezone
from decimal import ROUND_HALF_UP, Decimal
from pathlib import Path
from typing import Any, Protocol

WINDOW_SECONDS = 30 * 60
DAY_SECONDS = 24 * 60 * 60
PAGE_SIZE = 2000   # most Ticks Deriv returns for one ticks_history on the public endpoint (checked 2026-12-21)
MAX_PIP_SIZE = 10  # as the bar's PipSize accepts


class Connection(Protocol):
    """Sends one request to Deriv and returns its answer, numbers parsed as Decimal."""

    def request(self, payload: dict[str, Any]) -> Awaitable[dict[str, Any]]: ...


class DerivError(Exception):
    """Deriv answered with an error, or with something this collector doesn't understand."""


@dataclass(frozen=True)
class Tick:
    quote_time: int    # Unix seconds
    quote: Decimal     # written with the symbol's pip size
    last_digit: int


def utc_midnight(day: date) -> int:
    """The Quote Time (Unix seconds) of the day's first instant, UTC."""
    return int(datetime(day.year, day.month, day.day, tzinfo=timezone.utc).timestamp())


def to_pip_size(quote: Decimal, pip_size: int) -> Decimal:
    """The quote written with `pip_size` places; halves away from zero, as the bar's PipSize does."""
    return quote.quantize(Decimal(1).scaleb(-pip_size), rounding=ROUND_HALF_UP)


def pip_size_of(ticks: list[Tick]) -> int:
    """The Pip Size of collected Ticks: the collector writes every quote with exactly its pip size's places
    (to_pip_size), so the places of the most precise of the first quotes give it back."""
    return max(-int(tick.quote.as_tuple().exponent) for tick in ticks[:1000])


def last_digit(quote: Decimal, pip_size: int) -> int:
    """The Last Digit: the last digit of the quote written with the symbol's pip size (PipSize.LastDigitOf)."""
    return int(to_pip_size(quote, pip_size).scaleb(pip_size)) % 10


def _pip_size(answer: dict[str, Any]) -> int:
    """Deriv sends the pip size as 2 or 2.0; anything else is refused, never guessed."""
    value = answer.get("pip_size")
    if value is None or Decimal(value) != Decimal(value).to_integral_value() or not 0 <= int(value) <= MAX_PIP_SIZE:
        raise DerivError(f"Unexpected pip_size in Deriv's answer: {value!r}")
    return int(value)


async def download_day(connection: Connection, symbol: str, day: date, page_size: int = PAGE_SIZE) -> list[Tick]:
    """Every Tick with a Quote Time in the UTC day, oldest first, as Deriv sends it (duplicates kept)."""
    start = utc_midnight(day)
    ticks: list[Tick] = []
    for window_start in range(start, start + DAY_SECONDS, WINDOW_SECONDS):
        ticks.extend(await _download_window(connection, symbol, window_start, window_start + WINDOW_SECONDS - 1, page_size))
    return ticks


async def _download_window(connection: Connection, symbol: str, start: int, end: int, page_size: int) -> list[Tick]:
    pages: list[list[Tick]] = []
    while end >= start:
        answer = await connection.request(
            {"ticks_history": symbol, "start": start, "end": end, "count": page_size, "style": "ticks"})
        if "error" in answer:
            raise DerivError(answer["error"].get("message", "Deriv refused the request"))
        pip_size = _pip_size(answer)
        history = answer["history"]
        page = [Tick(int(t), to_pip_size(Decimal(p), pip_size), last_digit(Decimal(p), pip_size))
                for t, p in zip(history["times"], history["prices"], strict=True)]
        pages.append(page)
        if len(page) < page_size:
            break
        # A full page: ask again for what lies before its oldest Tick. (A second copy of a Tick sharing that Quote
        # Time would be skipped, so a duplicate exactly at a page boundary can go unreported; the data stays right.)
        end = page[0].quote_time - 1
    return [tick for page in reversed(pages) for tick in page]


def without_duplicates(ticks: list[Tick]) -> tuple[list[Tick], list[int]]:
    """The Ticks with each Quote Time kept once (the first), and the Quote Times that came more than once."""
    seen: set[int] = set()
    kept: list[Tick] = []
    duplicates: list[int] = []
    for tick in ticks:
        if tick.quote_time in seen:
            duplicates.append(tick.quote_time)
        else:
            seen.add(tick.quote_time)
            kept.append(tick)
    return kept, duplicates


def default_root() -> Path:
    """The research folder beside the bar's logs and trades: local app data (~/.local/share on Linux)."""
    base = os.environ.get("LOCALAPPDATA")
    return (Path(base) if base else Path.home() / ".local" / "share") / "LastDigit" / "research"


def write_atomically(path: Path, text: str) -> None:
    """The file appears only once complete: written beside it, then moved into place."""
    temporary = path.with_suffix(".partial")
    temporary.write_text(text, encoding="utf-8", newline="")
    temporary.replace(path)


class DayStore:
    """One symbol's collected days on disk: a CSV per UTC day, and a progress file of the finished ones."""

    def __init__(self, root: Path, symbol: str):
        self.symbol = symbol
        self.folder = root / symbol

    def path(self, day: date) -> Path:
        return self.folder / f"ticks-{day:%Y-%m-%d}.csv"

    def read(self, day: date) -> list[Tick]:
        with self.path(day).open(newline="", encoding="utf-8") as file:
            return [Tick(int(r["quote_time"]), Decimal(r["quote"]), int(r["last_digit"])) for r in csv.DictReader(file)]

    def write(self, day: date, ticks: list[Tick]) -> None:
        text = io.StringIO(newline="")
        writer = csv.writer(text, lineterminator="\n")
        writer.writerow(["quote_time", "quote", "last_digit"])
        writer.writerows([t.quote_time, str(t.quote), t.last_digit] for t in ticks)
        self.folder.mkdir(parents=True, exist_ok=True)
        write_atomically(self.path(day), text.getvalue())

    @property
    def progress_path(self) -> Path:
        return self.folder / "progress.json"

    def finished(self) -> dict[date, list[int]]:
        """Days recorded as complete whose file is still there, with the duplicate Quote Times found in each."""
        if not self.progress_path.exists():
            return {}
        recorded = json.loads(self.progress_path.read_text(encoding="utf-8"))["finished"]
        days = {date.fromisoformat(d): duplicates for d, duplicates in recorded.items()}
        return {d: duplicates for d, duplicates in days.items() if self.path(d).exists()}

    def record_finished(self, days: dict[date, list[int]]) -> None:
        self.folder.mkdir(parents=True, exist_ok=True)
        finished = {d.isoformat(): days[d] for d in sorted(days)}
        write_atomically(self.progress_path, json.dumps({"finished": finished}, indent=1))


@dataclass(frozen=True)
class Gap:
    """Ticks missing between two Quote Times (Unix seconds); at the period's edges, its start or end stands in."""
    before: int
    after: int

    @property
    def seconds(self) -> int:
        return self.after - self.before


@dataclass(frozen=True)
class Summary:
    """What a collection holds: its days, its Ticks, and the flaws found in them."""
    symbol: str
    first_day: date | None
    last_day: date | None
    missing_days: list[date]
    tick_count: int
    gaps: list[Gap]
    duplicates: list[int]   # Quote Times Deriv sent more than once (each kept once)


def find_gaps(quote_times: list[int], period_start: int, period_end: int) -> list[Gap]:
    """
    Intervals longer than the usual (median) spacing between Ticks, a single missing Tick included. The period's
    edges count too: the first Tick should come within one spacing of its start, the last within one of its end.
    """
    spacings = [b - a for a, b in zip(quote_times, quote_times[1:])]
    if not spacings:
        return []
    spacing = statistics.median(spacings)
    bounds = [period_start - spacing, *quote_times, period_end]
    found = [Gap(a, b) for a, b in zip(bounds, bounds[1:]) if b - a > spacing]
    return [Gap(max(g.before, period_start), g.after) for g in found]


def summarize(store: DayStore, days: list[date], finished: dict[date, list[int]]) -> Summary:
    present = [d for d in days if d in finished]
    quote_times = [t.quote_time for d in present for t in store.read(d)]
    gaps = find_gaps(quote_times, utc_midnight(present[0]), utc_midnight(present[-1]) + DAY_SECONDS) if present else []
    return Summary(
        symbol=store.symbol,
        first_day=present[0] if present else None,
        last_day=present[-1] if present else None,
        missing_days=[d for d in days if d not in finished],
        tick_count=len(quote_times),
        gaps=gaps,
        duplicates=sorted(t for d in present for t in finished[d]),
    )


def utc_text(seconds: int) -> str:
    return datetime.fromtimestamp(seconds, timezone.utc).strftime("%Y-%m-%d %H:%M:%S")


def write_summary(store: DayStore, summary: Summary) -> None:
    lines = [
        f"# Data summary: {summary.symbol}",
        "",
        f"- Period: {summary.first_day} to {summary.last_day} (UTC days)",
        f"- Ticks: {summary.tick_count:,}",
        f"- Missing days: {', '.join(map(str, summary.missing_days)) or 'none'}",
        f"- Gaps (longer than the usual spacing between Ticks): {len(summary.gaps)}",
        *[f"  - {utc_text(g.before)} to {utc_text(g.after)} UTC ({g.seconds} s)" for g in summary.gaps],
        f"- Duplicate Ticks (each kept once): {len(summary.duplicates)}",
        *[f"  - {utc_text(t)} UTC" for t in summary.duplicates],
        "",
    ]
    store.folder.mkdir(parents=True, exist_ok=True)
    write_atomically(store.folder / "summary.md", "\n".join(lines))


def read_collected(store: DayStore) -> tuple[list[Tick], Summary]:
    """Every finished day's Ticks, in time order, with the summary of them."""
    finished = store.finished()
    if not finished:
        raise ValueError(f"no collected days for {store.symbol}: run `digitstudy collect` first")
    first, last = min(finished), max(finished)
    days = [first + timedelta(days=i) for i in range((last - first).days + 1)]
    ticks = [tick for day in days if day in finished for tick in store.read(day)]
    return ticks, summarize(store, days, finished)


def period(days: int, today: date) -> list[date]:
    """The `days` complete UTC days before `today`, oldest first."""
    return [today - timedelta(days=n) for n in range(days, 0, -1)]


async def collect(connection: Connection, symbol: str, days: int, today: date, root: Path,
                  page_size: int = PAGE_SIZE) -> Summary:
    """
    Downloads every day of the period not yet finished, newest first, saving and recording each when complete, then
    writes and returns the summary. A failure leaves the finished days in place for the next run.
    """
    store = DayStore(root, symbol)
    wanted = period(days, today)
    finished = store.finished()
    for day in reversed(wanted):
        if day in finished:
            continue
        ticks, duplicates = without_duplicates(await download_day(connection, symbol, day, page_size))
        store.write(day, ticks)
        finished[day] = duplicates
        store.record_finished(finished)
    summary = summarize(store, wanted, finished)
    write_summary(store, summary)
    return summary
