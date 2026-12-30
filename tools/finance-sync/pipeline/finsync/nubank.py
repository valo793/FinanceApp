"""Nubank account-statement CSV adapter (D-07): `Data,Valor,Identificador,Descrição`, DD/MM/AAAA, dot decimal.

`parse` is the Silver parsing step for one file: all rows or nothing (any bad row quarantines the whole file).
"""

from __future__ import annotations

import csv
import re
from datetime import date

from .canonical import Quarantine, normalize, sha256_hex

INSTITUTION, ADAPTER, ADAPTER_VERSION = "nubank", "nubank_account_csv", "1.0.0"
HEADER = ["Data", "Valor", "Identificador", "Descrição"]
MAX_ROWS = 20_000

# Institution rules, in order: (rule_id, normalised prefix, kind, required sign).
RULES = [
    {"rule_id": "nubank.refund", "prefix": "estorno", "kind": "refund", "sign": 1},
    {"rule_id": "nubank.card_payment", "prefix": "pagamento de fatura", "kind": "card_payment", "sign": -1},
    {"rule_id": "nubank.rdb_in", "prefix": "aplicacao rdb", "kind": "investment_contribution", "sign": -1},
    {"rule_id": "nubank.rdb_out", "prefix": "resgate rdb", "kind": "investment_withdrawal", "sign": 1},
    {"rule_id": "nubank.debit", "prefix": "compra no debito", "kind": "expense", "sign": -1},
    {"rule_id": "nubank.boleto", "prefix": "pagamento de boleto", "kind": "expense", "sign": -1},
    {"rule_id": "nubank.pix_out", "prefix": "transferencia enviada pelo pix", "kind": "expense", "sign": -1},
    {"rule_id": "nubank.pix_in", "prefix": "transferencia recebida pelo pix", "kind": "income", "sign": 1},
    # Money for investments moves the balance and is neither income nor expense; a purchase that comes back (+) undoes it.
    {"rule_id": "nubank.invest_in", "prefix": "aplicacao ", "kind": "investment_contribution", "sign": -1},
    {"rule_id": "nubank.invest_out", "prefix": "resgate ", "kind": "investment_withdrawal", "sign": 1},
    {"rule_id": "nubank.bdr_buy", "prefix": "compra de bdr", "kind": "investment_contribution", "sign": -1},
    {"rule_id": "nubank.bdr_buy_returned", "prefix": "compra de bdr", "kind": "investment_withdrawal", "sign": 1},
    {"rule_id": "nubank.bdr_sell", "prefix": "venda de bdr", "kind": "investment_withdrawal", "sign": 1},
    {"rule_id": "nubank.etf_buy", "prefix": "compra de etf", "kind": "investment_contribution", "sign": -1},
    {"rule_id": "nubank.etf_buy_returned", "prefix": "compra de etf", "kind": "investment_withdrawal", "sign": 1},
    {"rule_id": "nubank.etf_sell", "prefix": "venda de etf", "kind": "investment_withdrawal", "sign": 1},
    # The bank does not say what this credit is: a refund keeps the balance right without inflating income.
    {"rule_id": "nubank.credit", "prefix": "credito em conta", "kind": "refund", "sign": 1},
]

_AMOUNT = re.compile(r"-?\d{1,12}(\.\d{1,2})?")
_DATE = re.compile(r"(\d{2})/(\d{2})/(\d{4})")


def parse_amount(text: str) -> int:
    if not _AMOUNT.fullmatch(text):
        raise Quarantine(f"invalid amount {text!r}")
    negative = text.startswith("-")
    whole, _, frac = text.lstrip("-").partition(".")
    value = int(whole) * 100 + int((frac + "00")[:2])
    if value == 0:
        raise Quarantine("zero amount")
    return -value if negative else value


def parse_date(text: str) -> str:
    match = _DATE.fullmatch(text)
    if not match:
        raise Quarantine(f"invalid date {text!r}")
    try:
        return date(int(match[3]), int(match[2]), int(match[1])).isoformat()
    except ValueError as error:
        raise Quarantine(f"invalid date {text!r}") from error


def parse(raw: bytes) -> list[dict]:
    """Silver rows of one statement file, in file order. Raises Quarantine on anything unexpected."""
    try:
        text = raw.decode("utf-8")
    except UnicodeDecodeError as error:
        raise Quarantine("not utf-8") from error
    if "\x00" in text:
        raise Quarantine("binary content")
    lines = text.splitlines()
    if not lines or _cells(lines[0], "header") != HEADER:
        raise Quarantine("unknown header")
    rows = lines[1:]
    if not rows:
        raise Quarantine("no rows")
    if len(rows) > MAX_ROWS:
        raise Quarantine("too many rows")
    out = []
    for number, line in enumerate(rows, start=1):
        cells = _cells(line, f"row {number}")
        if len(cells) != 4:
            raise Quarantine(f"row {number}: expected 4 cells")
        try:
            posted, amount = parse_date(cells[0]), parse_amount(cells[1])
        except Quarantine as error:
            raise Quarantine(f"row {number}: {error}") from error
        if len(cells[3]) > 500 or len(cells[2]) > 128:
            raise Quarantine(f"row {number}: field too long")
        out.append({
            "row_number": number, "row_sha256": sha256_hex(line), "posted_date": posted,
            "amount_minor": amount, "external_id": cells[2].strip() or None,
            "description_raw": cells[3], "description_normalized": normalize(cells[3]),
        })
    return out


def _cells(line: str, where: str) -> list[str]:
    """One CSV line; a line the csv module cannot read (e.g. a field over its size limit) quarantines the file."""
    try:
        return next(csv.reader([line]), [])
    except csv.Error as error:
        raise Quarantine(f"{where}: unreadable csv ({error})") from error
