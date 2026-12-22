"""Command line: `uv run digitstudy collect --symbol R_100 --days 30`."""

from __future__ import annotations

import argparse
import asyncio
from collections.abc import Awaitable, Callable
from datetime import date, datetime, timezone
from pathlib import Path
from typing import Any

from digitstudy.collector import PAGE_SIZE, DerivError, Summary, collect, default_root
from digitstudy.deriv import PUBLIC_ENDPOINT, PublicConnection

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
    arguments = parser.parse_args()

    summary = asyncio.run(collect_with_retries(
        lambda: PublicConnection(arguments.endpoint), symbol=arguments.symbol, days=arguments.days,
        today=datetime.now(timezone.utc).date(), root=arguments.root))
    print(f"{summary.tick_count:,} Ticks of {summary.symbol}, {summary.first_day} to {summary.last_day}; "
          f"{len(summary.gaps)} gaps, {len(summary.duplicates)} duplicates. "
          f"Summary: {arguments.root / summary.symbol / 'summary.md'}")


if __name__ == "__main__":
    main()
