"""Command line: `uv run digitstudy collect --symbol R_100 --days 30`."""

from __future__ import annotations

import argparse
import asyncio
from datetime import datetime, timezone
from pathlib import Path

from digitstudy.collector import DerivError, collect, default_root
from digitstudy.deriv import PublicConnection

MAX_ATTEMPTS = 10


async def _collect_with_retries(symbol: str, days: int, root: Path) -> None:
    today = datetime.now(timezone.utc).date()
    for attempt in range(1, MAX_ATTEMPTS + 1):
        try:
            async with PublicConnection() as connection:
                summary = await collect(connection, symbol=symbol, days=days, today=today, root=root)
            print(f"{summary.tick_count:,} ticks of {symbol}, {summary.first_day} to {summary.last_day}; "
                  f"{len(summary.gaps)} gaps, {len(summary.duplicates)} duplicates. Summary: {root / symbol / 'summary.md'}")
            return
        except DerivError:
            raise                                      # Deriv refused: retrying won't help
        except Exception as error:                     # a dropped connection or timeout: resume after a pause
            if attempt == MAX_ATTEMPTS:
                raise
            wait = min(30, 2 ** (attempt - 1))
            print(f"Connection problem ({error}); resuming in {wait} s (attempt {attempt + 1} of {MAX_ATTEMPTS})")
            await asyncio.sleep(wait)


def main() -> None:
    parser = argparse.ArgumentParser(prog="digitstudy", description="The digit study (docs/specs/model-strategy.md)")
    commands = parser.add_subparsers(dest="command", required=True)
    collecting = commands.add_parser("collect", help="download past ticks from Deriv's public API")
    collecting.add_argument("--symbol", default="R_100")
    collecting.add_argument("--days", type=int, default=30)
    collecting.add_argument("--root", type=Path, default=default_root(), help="where the data goes (default: local app data)")
    arguments = parser.parse_args()
    if arguments.command == "collect":
        asyncio.run(_collect_with_retries(arguments.symbol, arguments.days, arguments.root))


if __name__ == "__main__":
    main()
