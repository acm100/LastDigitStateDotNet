"""The payout table: the user's contract CSVs first, the bar's export for the rest (ticket 02)."""

from decimal import Decimal

from digitstudy.payouts import OFFERED, Source, build_table, read_table

OLD_TRADES_HEADER = ("bought_at,settled_at,account,account_type,symbol,contract_type,digit,duration,stake,payout,profit,"
                     "result,contract_id,reason")                     # before the Strategy column
TRADES_HEADER = ("bought_at,settled_at,account,account_type,strategy,symbol,contract_type,digit,duration,stake,payout,"
                 "profit,result,contract_id,reason")
EXPORT_HEADER = "contract_type,digit,duration,stake,ask_price,payout,refusal"


def write(path, *lines):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text("\n".join(lines) + "\n", encoding="utf-8")


def an_export(root, overrides=None, refusals=None):
    """An export pricing every offered Contract at 1.09 per 1.00, with some changed or refused."""
    overrides, refusals = overrides or {}, refusals or {}
    rows = []
    for key in OFFERED:
        if key in refusals:
            rows.append(f"{key[0]},{key[1]},{key[2]},1.00,,,\"{refusals[key]}\"")
        else:
            rows.append(f"{key[0]},{key[1]},{key[2]},1.00,1.00,{overrides.get(key, '1.09')},")
    write(root / "payouts-export-R_100.csv", EXPORT_HEADER, *rows)


def test_every_digit_Contract_Deriv_offers_is_listed_for_1_and_2_ticks():
    assert len(OFFERED) == 76
    assert ("Over", 9, 1) not in OFFERED and ("Under", 0, 1) not in OFFERED
    assert ("Over", 8, 2) in OFFERED and ("Under", 1, 2) in OFFERED


def test_payouts_from_won_contracts_come_first_and_the_export_fills_the_rest(tmp_path):
    trades, research = tmp_path / "trades", tmp_path / "research"
    write(trades / "contracts-2026-12-21.csv", TRADES_HEADER,
          "2026-12-21T10:00:00+02:00,2026-12-21T10:00:02+02:00,DOT1,Demo,Double,R_100,Differs,4,1,1.00,1.09,0.09,Won,1,",
          "2026-12-21T10:05:00+02:00,2026-12-21T10:05:02+02:00,DOT1,Demo,Double,R_100,Differs,5,1,1.00,0.00,-1.00,Lost,2,")
    write(trades / "contracts-2026-12-22-v2.csv", TRADES_HEADER,      # newest wins; stake 2.00 pays 2.20 = 1.10 each
          "2026-12-22T09:00:00+02:00,2026-12-22T09:00:02+02:00,DOT1,Demo,Double,R_100,Differs,4,1,2.00,2.20,0.20,Won,3,",
          "2026-12-22T09:01:00+02:00,2026-12-22T09:01:02+02:00,DOT1,Demo,Double,R_50,Differs,6,1,1.00,1.50,0.50,Won,4,")
    write(trades / "contracts-2026-12-01.csv", OLD_TRADES_HEADER,
          "2026-12-01T10:00:00+02:00,2026-12-01T10:00:02+02:00,DOT1,Demo,R_100,Under,7,2,1.00,1.3612,0.3612,Won,5,")
    an_export(research, overrides={("Differs", 4, 1): "1.08"})

    table = build_table(trades_folder=trades, root=research, symbol="R_100")

    assert table.payouts[("Differs", 4, 1)] == (Decimal("1.10"), Source.WON)   # the newest won Contract
    assert table.payouts[("Differs", 5, 1)] == (Decimal("1.09"), Source.EXPORT)   # a loss tells no payout
    assert table.payouts[("Differs", 6, 1)] == (Decimal("1.09"), Source.EXPORT)   # R_50's payout is not R_100's
    assert table.payouts[("Under", 7, 2)] == (Decimal("1.3612"), Source.WON)  # an older header still reads
    assert table.missing == {}
    assert read_table(research, "R_100") == table                            # written, and read back the same


def test_a_Contract_without_a_price_is_listed_as_missing_with_Derivs_reason(tmp_path):
    research = tmp_path / "research"
    an_export(research, refusals={("Matches", 3, 2): "Trading is suspended, try later."})

    table = build_table(trades_folder=tmp_path / "no-trades", root=research, symbol="R_100")

    assert table.missing == {("Matches", 3, 2): "Trading is suspended, try later."}
    assert ("Matches", 3, 2) not in table.payouts and len(table.payouts) == 75
    assert read_table(research, "R_100") == table                            # the file lists it too, with the reason


def test_without_an_export_every_Contract_not_traded_is_missing(tmp_path):
    table = build_table(trades_folder=tmp_path / "no-trades", root=tmp_path / "research", symbol="R_100")

    assert table.payouts == {} and len(table.missing) == 76
    assert set(table.missing.values()) == {"not exported from the bar yet"}


def test_a_contract_file_with_columns_missing_is_skipped_not_fatal(tmp_path):
    trades, research = tmp_path / "trades", tmp_path / "research"
    write(trades / "contracts-2026-11-01.csv", "bought_at,symbol,contract_type,digit,stake,payout,result",   # no duration
          "2026-11-01T10:00:00+02:00,R_100,Differs,4,1.00,1.50,Won")
    write(trades / "contracts-2026-11-02.csv", "symbol,contract_type,digit,duration,stake,payout,result",   # no bought_at
          "R_100,Differs,4,1,1.00,1.50,Won")
    an_export(research)

    table = build_table(trades_folder=trades, root=research, symbol="R_100")

    assert table.payouts[("Differs", 4, 1)] == (Decimal("1.09"), Source.EXPORT)
