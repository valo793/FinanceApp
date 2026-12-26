"""Local read-only probe of a credit-card invoice PDF (Finance Sync).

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
from collections import Counter
from dataclasses import dataclass, field
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "pipeline"))
from finsync import invoice

MAX_BYTES = 20 * 1024 * 1024


@dataclass
class Report:
    closing_source: str | None = None
    date_lines: list[str] = field(default_factory=list)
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
    months = set(invoice.MONTHS.split("|"))

    def mask(match: re.Match) -> str:
        token = match[0]
        if token.isdigit():
            return "9"
        return "MMM" if token.upper() in months else "a"

    return re.sub(r"[A-Za-z]+|\d+", mask, invoice.norm(line))


DATE_WORDS = ("venc", "fecha", "emiss", "vigente", "periodo")
KEEP = {"data", "de", "do", "da", "dia", "em", "a", "ate", "fatura", "vencimento", "vence", "fechamento", "fecha",
        "emissao", "envio", "periodo", "vigente", "proxima", "melhor", "compra"}


def date_shape(line: str) -> str:
    """Like shape, but date-label words stay readable and each digit becomes 9, so a year shows its length."""
    months = set(invoice.MONTHS.split("|"))

    def mask(match: re.Match) -> str:
        token = match[0]
        if token.isdigit():
            return "9" * len(token)
        if token.upper() in months:
            return "MMM"
        return token if token in KEEP else "a"

    return re.sub(r"[a-z]+|\d+", mask, invoice.norm(line))


def date_context(lines: list[str]) -> list[str]:
    """Masked lines around every date label: the label line and its two neighbours, joined by ' / '."""
    found: list[str] = []
    for index, line in enumerate(lines):
        if any(word in invoice.norm(line) for word in DATE_WORDS):
            around = [date_shape(l) for l in lines[max(0, index - 1):index + 2]]
            text = " / ".join(around)
            if text not in found:
                found.append(text)
    return found[:15]


def analyse(lines: list[str], report: Report) -> None:
    lines = [line.strip() for line in lines if line.strip()]
    report.shapes.update(shape(line) for line in lines)
    entries, unread = invoice.scan(lines)
    report.entries = len(entries)
    report.dated_without_amount = len(unread)
    for entry in entries:
        report.kinds[entry.kind] += 1
    report.unread.update(" ".join(shape(line) for line in block) for block in unread)
    summary = invoice.read_summary(lines)
    report.labels = [name for name, value in summary.items() if value is not None]
    checks = invoice.reconcile(entries, summary)
    names = ("fatura anterior + lançamentos = total a pagar", "compras = total de compras")
    for name, ok in zip(names, checks):
        report.checks[name] = "não encontrado" if ok is None else ("confere" if ok else "não confere")
    try:
        _, _, report.closing_source = invoice.invoice_dates(lines)
    except ValueError:
        report.closing_source = None
        report.date_lines = date_context([line.strip() for line in lines if line.strip()])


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
    if report.text_found:
        out.append(f"Vencimento: encontrado; data de fechamento via: {report.closing_source}" if report.closing_source
                   else "Vencimento: não encontrado (o pipeline poria a fatura em quarentena)")
    if report.date_lines:
        out.append("Linhas com rótulo de data (anterior / rótulo / seguinte; a = palavra, 9 = dígito):")
        out += [f"  {text}" for text in report.date_lines]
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
