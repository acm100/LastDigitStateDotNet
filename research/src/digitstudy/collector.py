"""
Downloads past Ticks of one Volatility index from Deriv's public API, one UTC day at a time, into local files.

Deriv answers a ticks_history request with at most a page of the newest ticks between `start` and `end`, so each day is
asked for in half-hour windows, and a window whose answer comes back full is asked again for what lies before its
oldest tick (as the bar does, src/LastDigit.Deriv/DerivTickHistory.cs). A finished day is written to its own CSV file
and recorded in a progress file, so an interrupted run resumes with the first unfinished day.
"""

from __future__ import annotations

import csv
import json
import os
import statistics
from collections.abc import Awaitable
from dataclasses import dataclass
from datetime import date, datetime, timedelta, timezone
from decimal import Decimal
from pathlib import Path
from typing import Protocol

WINDOW_SECONDS = 30 * 60
PAGE_SIZE = 2000   # most ticks Deriv returns for one ticks_history on the public endpoint (checked 2026-12-21)
DAY_SECONDS = 24 * 60 * 60


class Connection(Protocol):
    """Sends one request to Deriv and returns its answer, numbers parsed as Decimal."""

    def request(self, payload: dict) -> Awaitable[dict]: ...


class DerivError(Exception):
    """Deriv answered with an error."""


@dataclass(frozen=True)
class Tick:
    time: int          # Unix seconds of the quote
    quote: Decimal     # written with the symbol's pip size
    last_digit: int


def last_digit(quote: Decimal, pip_size: int) -> int:
    """The final digit of the quote written with the symbol's pip size (as PipSize.LastDigitOf in the bar)."""
    return int(quote.scaleb(pip_size).to_integral_value()) % 10


async def download_day(connection: Connection, symbol: str, day: date, page_size: int = PAGE_SIZE) -> list[Tick]:
    """Every Tick with a quote time in the UTC day, oldest first, as Deriv sends it (duplicates kept)."""
    day_start = int(datetime(day.year, day.month, day.day, tzinfo=timezone.utc).timestamp())
    ticks: list[Tick] = []
    for window_start in range(day_start, day_start + DAY_SECONDS, WINDOW_SECONDS):
        ticks.extend(await _download_window(connection, symbol, window_start, window_start + WINDOW_SECONDS - 1, page_size))
    return ticks


async def _download_window(connection: Connection, symbol: str, start: int, end: int, page_size: int) -> list[Tick]:
    pages: list[list[Tick]] = []
    while end >= start:
        answer = await connection.request(
            {"ticks_history": symbol, "start": start, "end": end, "count": page_size, "style": "ticks"})
        if "error" in answer:
            raise DerivError(answer["error"].get("message", "Deriv refused the request"))
        pip_size = int(answer.get("pip_size", 2))
        history = answer["history"]
        places = Decimal(1).scaleb(-pip_size)
        page = [Tick(int(t), Decimal(p).quantize(places), last_digit(Decimal(p), pip_size))
                for t, p in zip(history["times"], history["prices"], strict=True)]
        pages.append(page)
        if len(page) < page_size:
            break
        end = page[0].time - 1          # a full page: ask again for what lies before its oldest tick
    return [tick for page in reversed(pages) for tick in page]


def default_root() -> Path:
    """The research folder beside the bar's logs and trades: local app data (~/.local/share on Linux)."""
    base = os.environ.get("LOCALAPPDATA")
    return (Path(base) if base else Path.home() / ".local" / "share") / "LastDigit" / "research"


def symbol_folder(root: Path, symbol: str) -> Path:
    return root / symbol


def day_path(root: Path, symbol: str, day: date) -> Path:
    return symbol_folder(root, symbol) / f"ticks-{day:%Y-%m-%d}.csv"


def without_duplicates(ticks: list[Tick]) -> tuple[list[Tick], list[int]]:
    """The ticks with each quote time kept once (the first), and the times that came more than once."""
    seen: set[int] = set()
    kept: list[Tick] = []
    duplicates: list[int] = []
    for tick in ticks:
        if tick.time in seen:
            duplicates.append(tick.time)
        else:
            seen.add(tick.time)
            kept.append(tick)
    return kept, duplicates


def read_day(root: Path, symbol: str, day: date) -> list[Tick]:
    with day_path(root, symbol, day).open(newline="", encoding="utf-8") as file:
        return [Tick(int(r["time"]), Decimal(r["quote"]), int(r["last_digit"])) for r in csv.DictReader(file)]


def write_day(root: Path, symbol: str, day: date, ticks: list[Tick]) -> None:
    path = day_path(root, symbol, day)
    temporary = path.with_suffix(".partial")
    with temporary.open("w", newline="", encoding="utf-8") as file:
        writer = csv.writer(file)
        writer.writerow(["time", "quote", "last_digit"])
        for tick in ticks:
            writer.writerow([tick.time, str(tick.quote), tick.last_digit])
    temporary.replace(path)            # a day file exists only once it is complete


def period(days: int, today: date) -> list[date]:
    """The `days` complete UTC days before `today`, oldest first."""
    return [today - timedelta(days=n) for n in range(days, 0, -1)]


def progress_path(root: Path, symbol: str) -> Path:
    return symbol_folder(root, symbol) / "progress.json"


def finished_days(root: Path, symbol: str) -> dict[date, list[int]]:
    """Days recorded as complete whose file is still there, with the duplicate quote times found in each."""
    path = progress_path(root, symbol)
    if not path.exists():
        return {}
    recorded = json.loads(path.read_text(encoding="utf-8"))["finished"]
    return {date.fromisoformat(d): dups for d, dups in recorded.items() if day_path(root, symbol, date.fromisoformat(d)).exists()}


def _record_finished(root: Path, symbol: str, days: dict[date, list[int]]) -> None:
    path = progress_path(root, symbol)
    temporary = path.with_suffix(".partial")
    finished = {d.isoformat(): days[d] for d in sorted(days)}
    temporary.write_text(json.dumps({"finished": finished}, indent=1), encoding="utf-8")
    temporary.replace(path)


@dataclass(frozen=True)
class Summary:
    """What a collection holds: its days, its Ticks, and the flaws found in them."""
    symbol: str
    first_day: date | None
    last_day: date | None
    missing_days: list[date]
    tick_count: int
    gaps: list[tuple[int, int]]     # (last tick before, first tick after), Unix seconds
    duplicates: list[int]           # quote times Deriv sent more than once (kept once)


def summarize(root: Path, symbol: str, days: list[date], finished: dict[date, list[int]]) -> Summary:
    """Gaps are intervals longer than twice the usual (median) spacing, judged across day boundaries too."""
    present = [d for d in days if d in finished]
    times = [t.time for d in present for t in read_day(root, symbol, d)]
    spacings = [b - a for a, b in zip(times, times[1:])]
    usual = statistics.median(spacings) if spacings else 0
    gaps = [(a, b) for a, b in zip(times, times[1:]) if b - a > 2 * usual]
    return Summary(
        symbol=symbol,
        first_day=present[0] if present else None,
        last_day=present[-1] if present else None,
        missing_days=[d for d in days if d not in finished],
        tick_count=len(times),
        gaps=gaps,
        duplicates=sorted(t for d in present for t in finished[d]),
    )


def _utc(seconds: int) -> str:
    return datetime.fromtimestamp(seconds, timezone.utc).strftime("%Y-%m-%d %H:%M:%S")


def write_summary(root: Path, summary: Summary) -> None:
    lines = [
        f"# Data summary: {summary.symbol}",
        "",
        f"- Period: {summary.first_day} to {summary.last_day} (UTC days)",
        f"- Ticks: {summary.tick_count:,}",
        f"- Missing days: {', '.join(map(str, summary.missing_days)) or 'none'}",
        f"- Gaps (more than twice the usual spacing): {len(summary.gaps)}",
        *[f"  - {_utc(a)} to {_utc(b)} UTC ({b - a} s)" for a, b in summary.gaps],
        f"- Duplicate ticks (kept once): {len(summary.duplicates)}",
        *[f"  - {_utc(t)} UTC" for t in summary.duplicates],
        "",
    ]
    (symbol_folder(root, summary.symbol) / "summary.md").write_text("\n".join(lines), encoding="utf-8")


async def collect(connection: Connection, symbol: str, days: int, today: date, root: Path,
                  page_size: int = PAGE_SIZE) -> Summary:
    """
    Downloads every day of the period not yet finished, newest first, saving and recording each when complete, then
    writes and returns the summary. A failure leaves the finished days in place for the next run.
    """
    symbol_folder(root, symbol).mkdir(parents=True, exist_ok=True)
    days_wanted = period(days, today)
    finished = finished_days(root, symbol)
    for day in reversed(days_wanted):
        if day in finished:
            continue
        ticks, duplicates = without_duplicates(await download_day(connection, symbol, day, page_size))
        write_day(root, symbol, day, ticks)
        finished[day] = duplicates
        _record_finished(root, symbol, finished)
    summary = summarize(root, symbol, days_wanted, finished)
    write_summary(root, summary)
    return summary
