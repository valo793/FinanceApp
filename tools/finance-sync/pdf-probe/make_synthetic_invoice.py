"""Writes a synthetic credit-card invoice PDF for the probe and, later, for the staging end-to-end test.

Every name, amount and date is fictitious and the document says so on each page. The layout follows the lines the
probe reads ("DD MMM description amount" plus a summary); it carries no logo or brand of any bank.

    python make_synthetic_invoice.py out.pdf [--password-from-env VAR]
"""
from __future__ import annotations

import argparse
import os
import sys
from pathlib import Path

PREVIOUS = 120000  # cents
ENTRIES = [  # (day, month, description, cents); purchases positive, payments and credits negative
    ("03", "DEZ", "Pagamento em 03 DEZ", -120000),
    ("04", "DEZ", "Mercado Exemplo", 18990),
    ("06", "DEZ", "Farmacia Ficticia", 4550),
    ("08", "DEZ", "Loja Modelo - Parcela 2/6", 25000),
    ("08", "DEZ", "Loja Modelo - Parcela 2/6", 25000),  # legitimate repeat: two items, same parcel
    ("11", "DEZ", "Assinatura Teste", 5490),
    ("11", "DEZ", 'IOF de "Assinatura Teste"', 192),
    ("15", "DEZ", "Estorno - Farmacia Ficticia", -4550),
    ("20", "DEZ", "Restaurante Imaginario", 13275),
    ("02", "JAN", "Posto Hipotetico", 21000),
]


def brl(value: int) -> str:
    sign = "-" if value < 0 else ""
    whole, rest = divmod(abs(value), 100)
    return f"{sign}R$ {whole:,}".replace(",", ".") + f",{rest:02d}"


def build(target: Path, password: str | None, *, total_delta: int = 0, purchases_delta: int = 0) -> None:
    from fpdf import FPDF

    total = PREVIOUS + sum(value for *_, value in ENTRIES)
    purchases = sum(v for _, _, d, v in ENTRIES if v > 0 and not d.startswith(("IOF",)))
    pdf = FPDF(format="A4")
    pdf.set_auto_page_break(True, margin=15)
    if password:
        from fpdf.enums import EncryptionMethod
        pdf.set_encryption(owner_password=password + "-owner", user_password=password,
                           encryption_method=EncryptionMethod.AES_256)
    pdf.add_page()
    pdf.set_font("Helvetica", size=10)

    def row(left: str, right: str = "") -> None:
        pdf.cell(150, 6, left)
        pdf.cell(30, 6, right, align="R", new_x="LMARGIN", new_y="NEXT")

    row("DOCUMENTO SINTETICO DE TESTE - DADOS FICTICIOS")
    row("Fatura de cartao de credito - titular ficticio")
    row("Fechamento: 02 JAN 2027")
    row("Vencimento: 05 JAN 2027")
    row("")
    row("RESUMO DA FATURA")
    row("Fatura anterior", brl(PREVIOUS))
    row("Pagamento recebido", brl(-120000))
    row("Total de compras de todos os cartoes", brl(purchases + purchases_delta))
    row("Total a pagar", brl(total + total_delta))
    pdf.add_page()
    row("DOCUMENTO SINTETICO DE TESTE - DADOS FICTICIOS")
    row("TRANSACOES")
    for day, month, description, value in ENTRIES:
        if description.startswith("IOF"):
            row(f"{day} {month} {description} {brl(value)}")
            continue
        row(f"{day} {month}")
        if description == "Assinatura Teste":
            row(f"**** 1234 {description}")
            row("USD 9.99 = BRL 54.90")
            row("Conversao: USD 1.00 = R$ 5,50")
            row(brl(value))
        elif description.startswith("Pagamento"):
            pdf.cell(pdf.get_string_width(description + " "), 6, description + " ", new_x="RIGHT")
            pdf.set_font("Symbol", size=10)
            pdf.cell(pdf.get_string_width("-"), 6, "-", new_x="RIGHT")
            pdf.set_font("Helvetica", size=10)
            pdf.cell(0, 6, brl(abs(value)), new_x="LMARGIN", new_y="NEXT")
        else:
            row(f"**** 1234 {description} {brl(value)}")
    row("")
    row("DOCUMENTO SINTETICO DE TESTE - DADOS FICTICIOS")
    pdf.output(str(target))


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("out", type=Path)
    parser.add_argument("--password-from-env", metavar="VAR", help="read the synthetic password from this variable")
    args = parser.parse_args(argv)
    password = os.environ.get(args.password_from_env) if args.password_from_env else None
    if args.password_from_env and not password:
        print(f"{args.password_from_env} is empty", file=sys.stderr)
        return 1
    build(args.out, password)
    print(f"synthetic invoice written: {args.out.name}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
