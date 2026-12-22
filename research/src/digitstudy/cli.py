"""Command line: `uv run digitstudy collect --symbol R_100 --days 30`, `uv run digitstudy payouts`, `uv run digitstudy report`."""

from __future__ import annotations

import argparse
import asyncio
from collections.abc import Awaitable, Callable
from datetime import date, datetime, timezone
from pathlib import Path
from typing import Any

from digitstudy.collector import PAGE_SIZE, DerivError, Summary, collect, default_root
from digitstudy.deriv import PUBLIC_ENDPOINT, PublicConnection
from digitstudy.ladder import FIXTURE, default_models_folder, write_fixture
from digitstudy.payouts import Source, build_table, default_trades_folder, table_path
from digitstudy.report import REPORTS, study_report

MAX_ATTEMPTS = 10


async def collect_with_retries(connect: Callable[[], Any], *, symbol: str, days: int, today: date, root: Path,
                               page_size: int = PAGE_SIZE,
                               sleep: Callable[[float], Awaitable[None]] = asyncio.sleep) -> Summary:
    """
    Collects the period, opening a new connection after each drop and resuming with the first unfinished day; it
    waits 1, 2, 4… up to 30 s between attempts. A refusal by Deriv is not retried: asking again won't help.
    """
    for attempt in range(1, MAX_ATTEMPTS + 1):
        try:
            connection = connect()
            if hasattr(connection, "__aenter__"):
                async with connection as open_connection:
                    return await collect(open_connection, symbol, days, today, root, page_size)
            return await collect(connection, symbol, days, today, root, page_size)
        except DerivError:
            raise
        except Exception as error:   # a dropped connection or a timeout
            if attempt == MAX_ATTEMPTS:
                raise
            wait = min(30, 2 ** (attempt - 1))
            print(f"Connection problem ({error}); resuming in {wait} s (attempt {attempt + 1} of {MAX_ATTEMPTS})")
            await sleep(wait)
    raise AssertionError("unreachable")


def main() -> None:
    parser = argparse.ArgumentParser(prog="digitstudy", description="The digit study (docs/specs/model-strategy.md)")
    commands = parser.add_subparsers(dest="command", required=True)
    collecting = commands.add_parser("collect", help="download past Ticks from Deriv's public API")
    collecting.add_argument("--symbol", default="R_100")
    collecting.add_argument("--days", type=int, default=30)
    collecting.add_argument("--root", type=Path, default=default_root(),
                            help="where the data goes (default: local app data, outside the repository)")
    collecting.add_argument("--endpoint", default=PUBLIC_ENDPOINT, help="Deriv's public WebSocket endpoint")
    pricing = commands.add_parser("payouts", help="merge the contract CSVs and the bar's Demo price export")
    pricing.add_argument("--symbol", default="R_100")
    pricing.add_argument("--root", type=Path, default=default_root(), help="the research data folder")
    pricing.add_argument("--trades", type=Path, default=default_trades_folder(), help="the bar's contract CSVs")
    reporting = commands.add_parser("report", help="run the chance baseline and the backtests through the gate and write the report")
    reporting.add_argument("--symbol", default="R_100")
    reporting.add_argument("--root", type=Path, default=default_root(), help="the research data folder")
    reporting.add_argument("--reports", type=Path, default=REPORTS, help="where the report goes (committed)")
    reporting.add_argument("--models", type=Path, default=default_models_folder(),
                           help="where the models go (default: local app data, where the bar looks)")
    commands.add_parser("fixture", help="write the tiny model the bar's tests load (tests/LastDigit.Tests/Fixtures)")
    arguments = parser.parse_args()

    if arguments.command == "payouts":
        report_payouts(arguments.symbol, arguments.root, arguments.trades)
        return
    if arguments.command == "fixture":
        write_fixture()
        print(f"Fixture: {FIXTURE}")
        return
    if arguments.command == "report":
        path = study_report(root=arguments.root, symbol=arguments.symbol, reports=arguments.reports,
                            today=datetime.now(timezone.utc).date(), models=arguments.models)
        print(f"Report: {path}")
        return

    summary = asyncio.run(collect_with_retries(
        lambda: PublicConnection(arguments.endpoint), symbol=arguments.symbol, days=arguments.days,
        today=datetime.now(timezone.utc).date(), root=arguments.root))
    print(f"{summary.tick_count:,} Ticks of {summary.symbol}, {summary.first_day} to {summary.last_day}; "
          f"{len(summary.gaps)} gaps, {len(summary.duplicates)} duplicates. "
          f"Summary: {arguments.root / summary.symbol / 'summary.md'}")


def report_payouts(symbol: str, root: Path, trades: Path) -> None:
    table = build_table(trades_folder=trades, root=root, symbol=symbol)
    sources = [source for _, source in table.payouts.values()]
    print(f"{len(table.payouts)} payouts for {symbol}: {sources.count(Source.WON)} from won Contracts, "
          f"{sources.count(Source.EXPORT)} from the Demo export, {len(table.missing)} missing. "
          f"Table: {table_path(root, symbol)}")
    for (kind, digit, duration), reason in table.missing.items():
        print(f"  missing: {kind} {digit}, Duration {duration} ({reason})")


if __name__ == "__main__":
    main()
