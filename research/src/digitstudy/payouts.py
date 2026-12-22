"""The payout table: what 1.00 of Stake pays back on a win, per Contract the study simulates.

Two sources, best first: the user's won Contracts in the bar's contract CSVs (the payout Deriv really paid), then the
price table the bar exports from Demo proposals. Anything neither names is listed as missing, with the reason.
"""

from __future__ import annotations

import csv
from collections.abc import Callable
import io
from dataclasses import dataclass, field
from datetime import datetime
from decimal import Decimal, InvalidOperation
from enum import StrEnum
from pathlib import Path
from typing import NamedTuple

from digitstudy.collector import default_root, write_atomically

# Each digit contract type: the predicted digits Deriv offers it on, and whether it wins on a Last Digit.
KINDS: dict[str, tuple[range, Callable[[int, int], bool]]] = {
    "Differs": (range(10), lambda last, digit: last != digit),
    "Matches": (range(10), lambda last, digit: last == digit),
    "Over": (range(9), lambda last, digit: last > digit),       # Over 9 can never win, so Deriv refuses it
    "Under": (range(1, 10), lambda last, digit: last < digit),  # ...and Under 0
}
DURATIONS = (1, 2)


class Contract(NamedTuple):
    """A digit Contract the study simulates: its type, predicted digit and Duration in Ticks."""
    kind: str
    digit: int
    duration: int

    def wins_on(self, last_digit: int) -> bool:
        """Whether it wins when its Duration ends on this Last Digit."""
        return KINDS[self.kind][1](last_digit, self.digit)

    def __str__(self) -> str:
        return f"{self.kind} {self.digit}"


OFFERED: tuple[Contract, ...] = tuple(
    Contract(kind, digit, duration) for duration in DURATIONS for kind, (digits, _) in KINDS.items() for digit in digits
)
NOT_EXPORTED = "not exported from the bar yet"
TABLE_HEADER = ("contract_type", "digit", "duration", "payout_per_stake", "source", "missing_reason")


class Source(StrEnum):
    """Where a payout came from, best first."""
    WON = "won"          # a won Contract in the bar's contract CSVs
    EXPORT = "export"    # the bar's Demo price export
    MISSING = "missing"  # neither: the table says why


@dataclass(frozen=True)
class PayoutTable:
    payouts: dict[Contract, tuple[Decimal, Source]] = field(default_factory=dict)  # key -> (payout per 1.00, source)
    missing: dict[Contract, str] = field(default_factory=dict)  # key -> why there is no payout


def default_trades_folder() -> Path:
    """Where the bar writes its contract CSVs: beside the research folder."""
    return default_root().parent / "trades"


def _decimal(text: str | None) -> Decimal | None:
    try:
        return Decimal(text) if text else None
    except InvalidOperation:
        return None


def _contract(row: dict[str, str]) -> Contract | None:
    try:
        key = Contract(row["contract_type"], int(row["digit"]), int(row["duration"]))
    except (ContractError, TypeError, ValueError):
        return None
    return key if key in OFFERED else None


def _per_stake(row: dict[str, str]) -> Decimal | None:
    stake, payout = _decimal(row.get("stake")), _decimal(row.get("payout"))
    return payout / stake if stake and payout else None


def from_won_contracts(folder: Path, symbol: str) -> dict[Contract, Decimal]:
    """Payout per 1.00 of Stake from the newest won Contract of each kind on this symbol."""
    newest: dict[Contract, tuple[datetime, Decimal]] = {}
    for path in sorted(folder.glob("contracts-*.csv")) if folder.is_dir() else []:
        with path.open(encoding="utf-8", newline="") as file:
            for row in csv.DictReader(file):
                key, per_stake = _contract(row), _per_stake(row)
                if key is None or per_stake is None or row.get("result") != "Won" or row.get("symbol") != symbol:
                    continue
                try:
                    bought_at = datetime.fromisoformat(row["bought_at"])
                except (ContractError, TypeError, ValueError):
                    continue
                if key not in newest or bought_at >= newest[key][0]:
                    newest[key] = (bought_at, per_stake)
    return {key: per_stake for key, (_, per_stake) in newest.items()}


def from_export(root: Path, symbol: str) -> tuple[dict[Contract, Decimal], dict[Contract, str]]:
    """Payout per 1.00 of Stake from the bar's Demo price export, and Deriv's reason for each Contract it refused."""
    path = root / f"payouts-export-{symbol}.csv"
    prices: dict[Contract, Decimal] = {}
    refusals: dict[Contract, str] = {}
    if not path.is_file():
        return prices, refusals
    with path.open(encoding="utf-8", newline="") as file:
        for row in csv.DictReader(file):
            key, per_stake = _contract(row), _per_stake(row)
            if key is None:
                continue
            if per_stake is not None and not row.get("refusal"):
                prices[key] = per_stake
            else:
                refusals[key] = row.get("refusal") or "no price in the export"
    return prices, refusals


def table_path(root: Path, symbol: str) -> Path:
    return root / f"payouts-{symbol}.csv"


def build_table(*, trades_folder: Path, root: Path, symbol: str) -> PayoutTable:
    """Merge both sources, won Contracts first, and write the table, missing combinations included, beside the ticks."""
    won = from_won_contracts(trades_folder, symbol)
    exported, refusals = from_export(root, symbol)
    table = PayoutTable()
    for key in OFFERED:
        if key in won:
            table.payouts[key] = (won[key], Source.WON)
        elif key in exported:
            table.payouts[key] = (exported[key], Source.EXPORT)
        else:
            table.missing[key] = refusals.get(key, NOT_EXPORTED)
    _write_table(table_path(root, symbol), table)
    return table


def _write_table(path: Path, table: PayoutTable) -> None:
    text = io.StringIO()
    writer = csv.writer(text, lineterminator="\n")
    writer.writerow(TABLE_HEADER)
    for key in OFFERED:
        if key in table.payouts:
            per_stake, source = table.payouts[key]
            writer.writerow((*key, per_stake, source, ""))
        else:
            writer.writerow((*key, "", Source.MISSING, table.missing[key]))
    path.parent.mkdir(parents=True, exist_ok=True)
    write_atomically(path, text.getvalue())


def read_table(root: Path, symbol: str) -> PayoutTable:
    """The merged table as build_table wrote it: what the gate and the backtests price their Contracts at."""
    table = PayoutTable()
    with table_path(root, symbol).open(encoding="utf-8", newline="") as file:
        for row in csv.DictReader(file):
            key = _contract(row)
            if key is None:
                continue
            if row["source"] == Source.MISSING:
                table.missing[key] = row["missing_reason"]
            else:
                table.payouts[key] = (Decimal(row["payout_per_stake"]), Source(row["source"]))
    return table
