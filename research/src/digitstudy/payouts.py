"""The payout table: what 1.00 of Stake pays back on a win, per Contract the study simulates.

Two sources, best first: the user's won Contracts in the bar's contract CSVs (the payout Deriv really paid), then the
price table the bar exports from Demo proposals. Anything neither names is listed as missing, with the reason.
"""

from __future__ import annotations

import csv
from dataclasses import dataclass, field
from datetime import datetime
from decimal import Decimal, InvalidOperation
from pathlib import Path

from digitstudy.collector import write_atomically, default_root

Key = tuple[str, int, int]  # (contract type, predicted digit, Duration in ticks)

DURATIONS = (1, 2)
OFFERED: tuple[Key, ...] = tuple(
    (kind, digit, duration)
    for duration in DURATIONS
    for kind, digits in (("Differs", range(10)), ("Matches", range(10)), ("Over", range(9)), ("Under", range(1, 10)))
    for digit in digits
)
NOT_EXPORTED = "not exported from the bar yet"
TABLE_HEADER = ("contract_type", "digit", "duration", "payout_per_stake", "source")


@dataclass(frozen=True)
class PayoutTable:
    payouts: dict[Key, tuple[Decimal, str]] = field(default_factory=dict)  # key -> (payout per 1.00, "trades"/"export")
    missing: dict[Key, str] = field(default_factory=dict)  # key -> why there is no payout


def default_trades_folder() -> Path:
    """Where the bar writes its contract CSVs: beside the research folder."""
    return default_root().parent / "trades"


def _decimal(text: str | None) -> Decimal | None:
    try:
        return Decimal(text) if text else None
    except InvalidOperation:
        return None


def _key(row: dict[str, str]) -> Key | None:
    try:
        key = (row["contract_type"], int(row["digit"]), int(row["duration"]))
    except (KeyError, TypeError, ValueError):
        return None
    return key if key in OFFERED else None


def from_trades(folder: Path, symbol: str) -> dict[Key, Decimal]:
    """Payout per 1.00 of Stake from the newest won Contract of each kind on this symbol."""
    newest: dict[Key, tuple[datetime, Decimal]] = {}
    for path in sorted(folder.glob("contracts-*.csv")) if folder.is_dir() else []:
        with path.open(encoding="utf-8", newline="") as file:
            for row in csv.DictReader(file):
                key = _key(row)
                stake, payout = _decimal(row.get("stake")), _decimal(row.get("payout"))
                if key is None or row.get("result") != "Won" or row.get("symbol") != symbol or not stake or not payout:
                    continue
                try:
                    bought_at = datetime.fromisoformat(row["bought_at"])
                except (KeyError, TypeError, ValueError):
                    continue
                if key not in newest or bought_at >= newest[key][0]:
                    newest[key] = (bought_at, payout / stake)
    return {key: per_stake for key, (_, per_stake) in newest.items()}


def from_export(root: Path, symbol: str) -> tuple[dict[Key, Decimal], dict[Key, str]]:
    """Payout per 1.00 of Stake from the bar's Demo price export, and Deriv's reason for each Contract it refused."""
    path = root / f"payouts-export-{symbol}.csv"
    prices: dict[Key, Decimal] = {}
    refusals: dict[Key, str] = {}
    if not path.is_file():
        return prices, refusals
    with path.open(encoding="utf-8", newline="") as file:
        for row in csv.DictReader(file):
            key = _key(row)
            if key is None:
                continue
            stake, payout = _decimal(row.get("stake")), _decimal(row.get("payout"))
            if stake and payout and not row.get("refusal"):
                prices[key] = payout / stake
            else:
                refusals[key] = row.get("refusal") or "no price in the export"
    return prices, refusals


def table_path(root: Path, symbol: str) -> Path:
    return root / f"payouts-{symbol}.csv"


def build_table(*, trades_folder: Path, root: Path, symbol: str) -> PayoutTable:
    """Merge both sources, the contract CSVs first, and write the table beside the ticks."""
    traded = from_trades(trades_folder, symbol)
    exported, refusals = from_export(root, symbol)
    table = PayoutTable()
    for key in OFFERED:
        if key in traded:
            table.payouts[key] = (traded[key], "trades")
        elif key in exported:
            table.payouts[key] = (exported[key], "export")
        else:
            table.missing[key] = refusals.get(key, NOT_EXPORTED)
    _write_table(table_path(root, symbol), table)
    return table


def _write_table(path: Path, table: PayoutTable) -> None:
    lines = [",".join(TABLE_HEADER)]
    for (kind, digit, duration), (per_stake, source) in table.payouts.items():
        lines.append(f"{kind},{digit},{duration},{per_stake},{source}")
    path.parent.mkdir(parents=True, exist_ok=True)
    write_atomically(path, "\n".join(lines) + "\n")


def read_table(root: Path, symbol: str) -> dict[Key, tuple[Decimal, str]]:
    """The merged table as build_table wrote it, for the gate and the backtests."""
    with table_path(root, symbol).open(encoding="utf-8", newline="") as file:
        return {
            (row["contract_type"], int(row["digit"]), int(row["duration"])): (Decimal(row["payout_per_stake"]), row["source"])
            for row in csv.DictReader(file)
        }
