"""Text layout shared by the Nubank PDF adapter and its read-only probe."""
from __future__ import annotations

import re
import unicodedata
from dataclasses import dataclass, replace
from datetime import date

MONTHS = "JAN|FEV|MAR|ABR|MAI|JUN|JUL|AGO|SET|OUT|NOV|DEZ"
DAY_MONTH = rf"(?P<day>\d{{2}})\s+(?P<month>{MONTHS})\b"
DATED = re.compile(rf"^{DAY_MONTH}\s*", re.IGNORECASE)
FULL_DATE = re.compile(rf"{DAY_MONTH}\s+(?P<year>\d{{4}})\b", re.IGNORECASE)
AMOUNT = re.compile(r"(?<![\w.,])(?P<neg>[-\u2212]\s*)?(?:R\$\s*)?(?P<num>\d{1,3}(?:\.\d{3})*,\d{2})\s*$")
CARD_PREFIX = re.compile(r"^(?:[•*]+\s*)?\d{4}\s+")
INSTALLMENT = re.compile(r"\b(?:parcela\s+)?\d{1,2}\s*/\s*\d{1,2}\b")
SUMMARY = {
    "total_due": ("total a pagar", "total pagar", "valor total da fatura", "total desta fatura", "total da fatura"),
    "previous": ("fatura anterior", "saldo anterior"),
    "purchases": ("total de compras", "compras e debitos"),
    "iof": ("iof de compras internacionais",),
}
PURCHASE_KINDS = {"compra", "parcela", "internacional"}


def norm(text: str) -> str:
    return " ".join(unicodedata.normalize("NFKD", text).encode("ascii", "ignore").decode().lower().split())


def cents(match: re.Match) -> int:
    value = int(match["num"].replace(".", "").replace(",", ""))
    return -value if match["neg"] else value


def classify(body: str, amount: int) -> str:
    text = norm(body)
    if text.startswith("pagamento") or "pagamento recebido" in text:
        return "pagamento"
    if text.startswith(("estorno", "credito", "devolucao")) or amount < 0:
        return "estorno_credito"
    if re.search(r"\b(iof|juros|multa|encargo|encargos|anuidade|mora)\b", text):
        return "encargo_iof"
    if INSTALLMENT.search(text):
        return "parcela"
    if any(word in text for word in ("usd", "us$", "eur", "conversao", "cotacao")):
        return "internacional"
    return "compra"


def summary_amount(lines: list[str], labels: tuple[str, ...]) -> int | None:
    for index, line in enumerate(lines):
        if any(re.search(rf"\b{label}\b", norm(line)) for label in labels):
            found = AMOUNT.search(line)
            if not found and index + 1 < len(lines):
                found = AMOUNT.fullmatch(lines[index + 1])
            if found:
                return cents(found)
    return None


def ends_block(line: str) -> bool:
    text = norm(line)
    return bool(DATED.match(line)) or text.startswith("total") or any(
        label in text for labels in SUMMARY.values() for label in labels
    )


def entry_amount(block: list[str]) -> tuple[re.Match, int] | None:
    for index, line in enumerate(block):
        if "=" not in line and (found := AMOUNT.search(line)):
            return found, index
    return None


@dataclass
class Entry:
    day_month: re.Match
    description: str
    amount: int
    kind: str
    source: str


def scan(lines: list[str]) -> tuple[list[Entry], list[list[str]]]:
    entries, unread = [], []
    index = 0
    while index < len(lines):
        line = lines[index]
        dated = DATED.match(line)
        if not dated or FULL_DATE.match(line):
            index += 1
            continue
        start = index
        rest = line[dated.end():]
        block = [rest] if rest else []
        index += 1
        found = entry_amount(block)
        while not found and index < min(len(lines), start + 5) and not ends_block(lines[index]):
            block.append(lines[index])
            index += 1
            found = entry_amount(block)
        if not found:
            unread.append(lines[start:index])
            continue
        amount_match, at = found
        amount = cents(amount_match)
        description = CARD_PREFIX.sub("", " ".join(
            [line for line in block[:at] if "=" not in line] + [block[at][:amount_match.start()]]
        ).strip())
        kind = classify(description, amount)
        if kind == "compra" and any("=" in line for line in block[:at]):
            kind = "internacional"
        entries.append(Entry(dated, description, amount, kind, "\n".join(lines[start:index])))
    return entries, unread


def read_summary(lines: list[str]) -> dict[str, int | None]:
    return {name: summary_amount(lines, labels) for name, labels in SUMMARY.items()}


def reconcile(entries: list[Entry], summary: dict[str, int | None]) -> tuple[bool | None, bool | None]:
    previous, due, purchases = (summary[key] for key in ("previous", "total_due", "purchases"))
    return (
        None if previous is None or due is None else previous + sum(e.amount for e in entries) == due,
        None if purchases is None else sum(e.amount for e in entries if e.kind in PURCHASE_KINDS) == purchases,
    )


def settle_iof(entries: list[Entry], summary: dict[str, int | None]) -> list[Entry]:
    """The bank rounds each IOF line for display but charges the rounded sum. When that is the whole difference (at
    most one cent per line, confirmed by the IOF total of the summary), the largest line takes it."""
    lines = [e for e in entries if e.kind == "encargo_iof" and norm(e.description).startswith("iof")]
    if not lines or None in (summary["previous"], summary["total_due"], summary["iof"]):
        return entries
    gap = summary["previous"] + sum(e.amount for e in entries) - summary["total_due"]
    if not 0 < abs(gap) <= len(lines) or sum(e.amount for e in lines) - summary["iof"] != gap:
        return entries
    largest = max(lines, key=lambda e: e.amount)
    return [replace(e, amount=e.amount - gap) if e is largest else e for e in entries]


def as_date(match: re.Match, year: int) -> date:
    month = MONTHS.split("|").index(match["month"].upper()) + 1
    return date(year, month, int(match["day"]))


def on_or_before(match: re.Match, due: date) -> date:
    month = MONTHS.split("|").index(match["month"].upper()) + 1
    day = int(match["day"])
    return as_date(match, due.year - ((month, day) > (due.month, due.day)))


def labeled_date(lines: list[str], label: str, pattern: re.Pattern) -> re.Match | None:
    for index, line in enumerate(lines):
        if marker := re.search(rf"\b{label}\b", line):
            after = re.split(r"\b(?:vencimento|fechamento|emissao|periodo vigente)\b", line[marker.end():])[0]
            if match := pattern.search(after):
                return match
            before = line[:marker.start()]
            if match := pattern.search(before):
                if not before[match.end():].strip(" :-"):
                    return match
            for neighbor in lines[index + 1:index + 2] + lines[max(0, index - 1):index]:
                if match := pattern.fullmatch(neighbor):
                    return match
    return None


def invoice_dates(lines: list[str]) -> tuple[date, date, str]:
    normalized = [norm(line) for line in lines]
    match = labeled_date(normalized, "vencimento", FULL_DATE)
    if not match:
        raise ValueError("missing due date")
    due = as_date(match, int(match["year"]))
    short_date = re.compile(DAY_MONTH + r"(?:\s+(?P<year>\d{4})\b)?", re.IGNORECASE)
    period_end = re.compile(
        rf"\bperiodo vigente\s*:?\s*(?:de\s+)?\d{{2}}\s+(?:{MONTHS})\b(?:\s+\d{{4}})?"
        rf"\s+(?:a|ate)\s+{short_date.pattern}", re.IGNORECASE,
    )
    # This invoice's closing date. "Fechamento da próxima fatura" is the next one and is never used; a candidate
    # after the due date is skipped, not fatal.
    current = [line for line in normalized if "proxima fatura" not in line]
    for source, match in (
        ("período vigente", period_end.search(" ".join(current))),
        ("fechamento", labeled_date(current, "fechamento", short_date)),
        ("emissão", labeled_date(current, "emissao", short_date)),
    ):
        if match:
            closing = as_date(match, int(match["year"])) if match["year"] else on_or_before(match, due)
            if closing <= due:
                return due, closing, source
    return due, due, "vencimento"
