"""Nubank credit-card PDF adapter. Invoice debt is negative in the ledger."""
from __future__ import annotations

from io import BytesIO
from pathlib import Path

from . import invoice
from .canonical import Quarantine, normalize, sha256_hex

INSTITUTION, ADAPTER, ADAPTER_VERSION = "nubank", "nubank_card_invoice_pdf", "1.2.0"
RULES = [
    {"prefix": "pagamento", "sign": 1, "kind": "card_payment", "rule_id": "nubank.card_payment"},
    {"contains": "pagamento recebido", "sign": 1, "kind": "card_payment", "rule_id": "nubank.card_payment"},
    {"prefix": "", "sign": 1, "kind": "refund", "rule_id": "nubank.card_refund"},
    # parse() already refused any negative line that is not a purchase, installment or charge of the invoice.
    {"prefix": "", "sign": -1, "kind": "expense", "rule_id": "nubank.card_purchase"},
]


def extract_lines(raw: bytes, password_file: str | None) -> list[str]:
    from pypdf import PdfReader

    try:
        reader = PdfReader(BytesIO(raw), strict=False)
    except Exception:
        raise Quarantine("invalid pdf") from None

    if reader.is_encrypted:
        try:
            unlocked = reader.decrypt("")
            if not unlocked and password_file:
                unlocked = reader.decrypt(Path(password_file).read_text(encoding="utf-8").rstrip("\r\n"))
        except Exception:
            unlocked = False
        if not unlocked:
            raise Quarantine("encrypted pdf")

    try:
        return [line.strip() for page in reader.pages
                for line in (page.extract_text() or "").splitlines() if line.strip()]
    except Exception:
        raise Quarantine("invalid pdf") from None


def parse(raw: bytes, password_file: str | None = None) -> dict:
    lines = extract_lines(raw, password_file)
    entries, unread = invoice.scan(lines)
    if unread:
        raise Quarantine("dated entry without amount")
    if not entries:
        raise Quarantine("no invoice entries")
    summary = invoice.read_summary(lines)
    entries = invoice.settle_iof(entries, summary)
    balance_ok, purchases_ok = invoice.reconcile(entries, summary)
    if balance_ok is None or purchases_ok is None:
        raise Quarantine("missing invoice total")
    if not balance_ok:
        raise Quarantine("invoice total mismatch")
    if not purchases_ok:
        raise Quarantine("purchase total mismatch")

    try:
        due, closing, _ = invoice.invoice_dates(lines)
        dates = [closing if e.kind == "parcela" else invoice.on_or_before(e.day_month, due) for e in entries]
    except ValueError:
        raise Quarantine("missing or invalid invoice date") from None

    rows = []
    for number, (entry, posted) in enumerate(zip(entries, dates), start=1):
        credit = entry.kind in {"pagamento", "estorno_credito"}
        if not entry.amount or (entry.amount < 0) != credit:
            raise Quarantine("invalid invoice entry sign")
        if not entry.description or len(entry.description) > 500:
            raise Quarantine("invalid invoice description")
        rows.append({
            "row_number": number, "row_sha256": sha256_hex(entry.source), "posted_date": posted.isoformat(),
            "amount_minor": -entry.amount, "external_id": None, "description_raw": entry.description,
            "description_normalized": normalize(entry.description),
        })
    return {"rows": rows, "opening_balance_minor": -summary["previous"], "closing_balance_minor": -summary["total_due"]}
