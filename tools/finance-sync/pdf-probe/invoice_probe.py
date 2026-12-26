"""Local read-only probe of a credit-card invoice PDF (Finance Sync, before the PDF adapter exists).

Reads the PDF in memory, asks for its password with hidden input when it has one, and prints only counts, which
totals add up and errors. It never prints a description, amount, date or card digit, never writes a file, and never
touches the network, the database, Gmail or GitHub.

    python invoice_probe.py C:\\caminho\\fatura.pdf
"""
from __future__ import annotations

import argparse
import getpass
import re
import sys
import unicodedata
from collections import Counter
from dataclasses import dataclass, field
from pathlib import Path

MAX_BYTES = 20 * 1024 * 1024
MONTHS = "JAN|FEV|MAR|ABR|MAI|JUN|JUL|AGO|SET|OUT|NOV|DEZ"
AMOUNT = r"(?P<neg>[-\u2212]\s*)?(?:R\$\s*)?(?P<num>\d{1,3}(?:\.\d{3})*,\d{2})"
LINE = re.compile(rf"^(?P<day>\d{{2}})\s+(?P<mon>{MONTHS})\b\s*(?P<body>.*?)\s+{AMOUNT}\s*$", re.IGNORECASE)
DATED = re.compile(rf"^\d{{2}}\s+(?:{MONTHS})\b", re.IGNORECASE)
INSTALLMENT = re.compile(r"\b(?:parcela\s+)?\d{1,2}\s*/\s*\d{1,2}\b")
# Summary labels, matched on normalised text; the amount is the last one on the line.
SUMMARY = {
    "total_due": ("total a pagar", "valor total da fatura", "total desta fatura", "total da fatura"),
    "previous": ("fatura anterior", "saldo anterior"),
    "purchases": ("total de compras", "compras e debitos"),
}


def norm(text: str) -> str:
    return " ".join(unicodedata.normalize("NFKD", text).encode("ascii", "ignore").decode().lower().split())


def cents(match: re.Match) -> int:
    value = int(match["num"].replace(".", "").replace(",", ""))
    return -value if match["neg"] else value


@dataclass
class Report:
    pages: int = 0
    encrypted: bool = False
    text_found: bool = False
    entries: int = 0
    kinds: dict[str, int] = field(default_factory=lambda: dict.fromkeys(
        ("compra", "parcela", "pagamento", "estorno_credito", "encargo_iof", "internacional"), 0))
    dated_without_amount: int = 0
    labels: list[str] = field(default_factory=list)
    checks: dict[str, str] = field(default_factory=dict)
    errors: list[str] = field(default_factory=list)
    shapes: Counter = field(default_factory=Counter)
    unread: Counter = field(default_factory=Counter)


def shape(line: str) -> str:
    """Mask a line down to its layout: month -> MMM, letter runs -> a, digit runs -> 9; punctuation stays."""
    months = set(MONTHS.split("|"))

    def mask(match: re.Match) -> str:
        token = match[0]
        if token.isdigit():
            return "9"
        return "MMM" if token.upper() in months else "a"

    return re.sub(r"[A-Za-z]+|\d+", mask, norm(line))


def classify(body: str, amount: int) -> str:
    text = norm(body)
    if text.startswith("pagamento") or "pagamento recebido" in text:
        return "pagamento"
    if text.startswith(("estorno", "credito", "devolucao")) or amount < 0:
        return "estorno_credito"
    if any(word in text for word in ("iof", "juros", "multa", "encargo", "anuidade", "mora")):
        return "encargo_iof"
    if any(word in text for word in ("usd", "us$", "eur", "conversao", "cotacao")):
        return "internacional"
    if INSTALLMENT.search(text):
        return "parcela"
    return "compra"


def summary_amount(lines: list[str], labels: tuple[str, ...]) -> int | None:
    for line in lines:
        text = norm(line)
        if any(label in text for label in labels):
            found = list(re.finditer(AMOUNT, line))
            if found:
                return cents(found[-1])
    return None


DATE_PREFIX = re.compile(rf"^\d{{2}}\s+(?:{MONTHS})\b\s*", re.IGNORECASE)
CARD_PREFIX = re.compile(r"^\W*\d{4}\s+")  # the masked card digits that open each Nubank entry
BLOCK_LINES = 4


def ends_block(line: str) -> bool:
    text = norm(line)
    return bool(DATED.match(line)) or text.startswith("total") or any(
        label in text for labels in SUMMARY.values() for label in labels)


def entry_amount(block: list[str]) -> tuple[int, int] | None:
    """(amount in cents, index of its line) of an entry block; currency-rate lines (with '=') are skipped."""
    for index, line in enumerate(block):
        if "=" in line:
            continue
        found = list(re.finditer(AMOUNT, line))
        if found:
            return cents(found[-1]), index
    return None


def analyse(lines: list[str], report: Report) -> None:
    """An entry starts at a 'DD MMM' line; its description and amount are on that line or the next few."""
    total = purchases = 0
    lines = [line.strip() for line in lines if line.strip()]
    for line in lines:
        report.shapes[shape(line)] += 1
    i = 0
    while i < len(lines):
        if not DATED.match(lines[i]):
            i += 1
            continue
        rest = DATE_PREFIX.sub("", lines[i])
        block = [rest] if rest else []
        j = i + 1
        while entry_amount(block) is None and j < len(lines) and j <= i + BLOCK_LINES and not ends_block(lines[j]):
            block.append(lines[j])
            j += 1
        result = entry_amount(block)
        if result is None:
            report.dated_without_amount += 1
            report.unread[" / ".join(shape(line) for line in block) or "(só a data)"] += 1
            i = j
            continue
        amount, at = result
        body = CARD_PREFIX.sub("", " ".join(block[:at + 1]))
        kind = classify(body, amount)
        if kind == "compra" and any("=" in line for line in block):
            kind = "internacional"
        report.entries += 1
        report.kinds[kind] += 1
        total += amount
        if kind in ("compra", "parcela", "internacional"):
            purchases += amount
        i = j

    found = {name: summary_amount(lines, labels) for name, labels in SUMMARY.items()}
    report.labels = [name for name, value in found.items() if value is not None]

    def check(name: str, ok: bool | None) -> None:
        report.checks[name] = "não encontrado" if ok is None else ("confere" if ok else "não confere")

    due, previous = found["total_due"], found["previous"]
    check("soma dos lançamentos = total a pagar", None if due is None else total == due)
    check("fatura anterior + lançamentos = total a pagar",
          None if due is None or previous is None else previous + total == due)
    check("compras = total de compras", None if found["purchases"] is None else purchases == found["purchases"])


def open_pdf(path: Path, report: Report):
    from pypdf import PdfReader
    from pypdf.errors import PdfReadError

    if path.stat().st_size > MAX_BYTES:
        raise ValueError("arquivo maior que 20 MiB")
    try:
        reader = PdfReader(path, strict=False)
    except PdfReadError:
        raise ValueError("não é um PDF legível") from None
    report.encrypted = reader.is_encrypted
    if reader.is_encrypted and not reader.decrypt(""):
        for _ in range(3):
            secret = getpass.getpass("Senha do PDF (não aparece ao digitar): ")
            ok = bool(reader.decrypt(secret))
            del secret
            if ok:
                break
            print("Senha não aceita.", file=sys.stderr)
        else:
            raise ValueError("senha não aceita em 3 tentativas")
    return reader


def run(path: Path) -> Report:
    report = Report()
    try:
        reader = open_pdf(path, report)
        report.pages = len(reader.pages)
        lines: list[str] = []
        for page in reader.pages:
            lines.extend((page.extract_text() or "").splitlines())
        report.text_found = any(line.strip() for line in lines)
        if not report.text_found:
            report.errors.append("nenhum texto extraído: PDF de imagem exigiria OCR")
        else:
            analyse(lines, report)
            if report.entries == 0:
                report.errors.append("nenhuma linha no formato 'DD MMM ... valor' foi reconhecida")
    except ModuleNotFoundError as error:
        report.errors.append(f"dependência ausente: {error.name} (pip install -r requirements.txt)")
    except (OSError, ValueError) as error:
        report.errors.append(str(error) if isinstance(error, ValueError) else type(error).__name__)
    except Exception as error:  # a parser failure is reported by type only, never with document content
        report.errors.append(f"falha na leitura ({type(error).__name__})")
    return report


def render(report: Report, layout: bool = False) -> str:
    out = [
        f"Páginas: {report.pages}",
        f"Protegido por senha: {'sim' if report.encrypted else 'não'}",
        f"Texto extraível: {'sim' if report.text_found else 'não'}",
        f"Lançamentos reconhecidos: {report.entries}",
    ]
    out += [f"  {kind}: {count}" for kind, count in report.kinds.items()]
    out.append(f"Linhas com data e sem valor reconhecido: {report.dated_without_amount}")
    out.append("Rótulos de resumo encontrados: " + (", ".join(report.labels) or "nenhum"))
    out += [f"Total: {name}: {result}" for name, result in report.checks.items()]
    out += [f"ERRO: {error}" for error in report.errors]
    if report.unread:
        out.append("Lançamentos com data e sem valor (formato mascarado), com contagem:")
        out += [f"  {count:>3}x  {text}" for text, count in report.unread.most_common(20)]
    if layout and report.shapes:
        out.append("Formato mascarado de todas as linhas (a = palavra, 9 = número, MMM = mês), com contagem:")
        out += [f"  {count:>3}x  {text}" for text, count in report.shapes.most_common(80)]
    return "\n".join(out)


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("pdf", type=Path)
    parser.add_argument("--formato", action="store_true",
                        help="mostra o formato mascarado (sem letras nem números) de todas as linhas")
    args = parser.parse_args(argv)
    report = run(args.pdf)
    print(render(report, args.formato))
    if report.errors:
        return 1
    return 0 if "confere" in report.checks.values() else 2


if __name__ == "__main__":
    sys.exit(main())
