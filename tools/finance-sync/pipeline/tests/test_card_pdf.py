from collections import Counter
import json
from pathlib import Path
import sys

import pytest

from finsync import invoice, nubank_card
from finsync.canonical import Quarantine
from finsync.mail import FakeMailSource
from finsync.pipeline import Pipeline
from test_pipeline import REPO, SENDER, by_status, config, csv_bytes, gold_files, message, oracle

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "pdf-probe"))
from make_synthetic_invoice import build


def test_pdf_mail_to_gold(tmp_path, capfd, caplog):
    plain = tmp_path / "plain.pdf"
    encrypted = tmp_path / "encrypted.pdf"
    invalid = tmp_path / "invalid.pdf"
    secret = "senha-ficticia-apenas-teste"
    password_file = tmp_path / "pdf-password"
    password_file.write_bytes((secret + "\r\n").encode())
    wrong_file = tmp_path / "wrong-password"
    wrong_file.write_text("outra-senha-ficticia", encoding="utf-8")
    build(plain, None)
    build(encrypted, secret)
    build(invalid, None, total_delta=1)

    cfg = config(tmp_path)
    card = next(b for b in cfg["bindings"] if b["adapter"] == nubank_card.ADAPTER)
    card["password_file"] = str(password_file)
    cfg["bindings"] += [
        {**card, "binding_id": "card-without-password", "password_file": None},
        {**card, "binding_id": "card-wrong-password", "password_file": str(wrong_file)},
    ]
    cases = [
        ("plain.pdf", plain.read_bytes(), card["binding_id"], "application/pdf"),
        ("encrypted.pdf", encrypted.read_bytes(), card["binding_id"], "application/pdf"),
        ("missing.pdf", encrypted.read_bytes(), "card-without-password", "application/pdf"),
        ("wrong.pdf", encrypted.read_bytes(), "card-wrong-password", "application/pdf"),
        ("invalid.pdf", invalid.read_bytes(), card["binding_id"], "application/pdf"),
        ("cross.pdf", plain.read_bytes(), "nubank-conta-a", "application/pdf"),
        ("cross.csv", csv_bytes("extrato-conta-2026-12.csv"), card["binding_id"], "text/csv"),
    ]
    mail = []
    for index, (name, content, binding_id, mime) in enumerate(cases):
        cfg["routes"].append({"binding_id": binding_id, "senders": [SENDER],
                              "filename_pattern": name.replace(".", "[.]")})
        mail.append(message(str(index), name, content, mime=mime))
    mail.append(message("checking", "nubank-conta-a-2026-12.csv", csv_bytes("extrato-conta-2026-12.csv")))
    result = Pipeline(cfg, FakeMailSource(mail)).run()
    status = by_status(cfg)
    assert {item["filename"]: item["reason"] for item in status["quarantined"]} == {
        "missing.pdf": "encrypted pdf",
        "wrong.pdf": "encrypted pdf",
        "invalid.pdf": "invoice total mismatch",
        "cross.pdf": "CSV binding requires CSV",
        "cross.csv": "PDF binding requires .pdf",
    }

    batches = [json.loads(content) for name, content in gold_files(cfg).items() if not name.endswith(".report.json")]
    assert Counter(b["account_type"] for b in batches) == {"credit_card": 2, "checking": 1}
    for batch in batches:
        if batch["account_type"] == "checking":
            payment, = (e for e in batch["entries"] if e["kind"] == "card_payment")
            assert payment["amount_minor"] < 0
            continue
        entries = batch["entries"]
        assert Counter(e["kind"] for e in entries) == {"expense": 8, "card_payment": 1, "refund": 1}
        assert all((e["amount_minor"] < 0) == (e["kind"] == "expense") for e in entries)
        assert batch["reconciliation"]["status"] == "reconciled"
        assert batch["reconciliation"]["difference_minor"] == 0
        assert (batch["proposed_status"], batch["review_reasons"]) == ("ready", [])  # otherwise the server holds it
        assert oracle.batch_errors(batch) == []
        assert any(e["posted_date"] == "2026-12-04" for e in entries)
        assert any(e["posted_date"] == "2027-01-02" for e in entries)
        parcels = [e for e in entries if "Parcela 2/6" in e["description_raw"]]
        assert [e["posted_date"] for e in parcels] == ["2027-01-02"] * 2
        assert [e["occurrence"] for e in parcels] == [1, 2]
        assert len({e["entry_id"] for e in parcels}) == 2
    captured = capfd.readouterr()
    assert secret not in str(result) + captured.out + captured.err + caplog.text
    for file in Path(cfg["root"]).rglob("*"):
        if file.is_file():
            assert secret.encode() not in file.read_bytes()


def test_naming_a_gold_invoice_reprocesses_it_with_a_newer_adapter(tmp_path, monkeypatch):
    pdf = tmp_path / "Nubank_2027-01-05.pdf"
    build(pdf, None)
    cfg = config(tmp_path)
    card = next(b for b in cfg["bindings"] if b["adapter"] == nubank_card.ADAPTER)
    card["account_id"] = "44444444-4444-4444-8444-444444444444"  # the card account of the .NET import tests
    with monkeypatch.context() as old:
        old.setattr(nubank_card, "ADAPTER_VERSION", "1.0.0")
        old.setattr(nubank_card, "RULES", [r for r in nubank_card.RULES if r["sign"] > 0])
        held, = Pipeline(cfg).drop(pdf, card["binding_id"])["processed"]
    assert held["proposed_status"] == "needs_review"
    before = gold_files(cfg)

    assert Pipeline(cfg).reprocess()["processed"] == []  # only a named file is reopened
    ready, = Pipeline(cfg).reprocess(held["sha256"])["processed"]
    assert ready["proposed_status"] == "ready"
    assert ready["idempotency_key"] != held["idempotency_key"]
    after = gold_files(cfg)
    assert len(after) == 2 and before.items() <= after.items()
    assert Pipeline(cfg).reprocess(held["sha256"])["processed"] == []  # same version: still a replay
    assert gold_files(cfg) == after

    # The batch the .NET tests import is what this adapter writes (the PDF bytes, so the hashes, vary per build).
    batch = json.loads(after[f"{ready['idempotency_key']}.json"])
    fixture = json.loads((REPO / "tests/FinanceApp.IntegrationTests/FinanceSync/batches"
                          / "fatura-sintetica__nubank-cartao-sintetico.json").read_text(encoding="utf-8"))
    assert oracle.batch_errors(fixture) == []
    assert fixture["source"]["adapter_version"] == batch["source"]["adapter_version"]
    facts = ("posted_date", "amount_minor", "kind", "classification", "description_raw", "dedupe_key")
    assert [[e[k] for k in facts] for e in fixture["entries"]] == [[e[k] for k in facts] for e in batch["entries"]]


def test_pdf_purchase_total_must_reconcile(tmp_path):
    target = tmp_path / "bad-purchases.pdf"
    build(target, None, purchases_delta=1)
    with pytest.raises(Quarantine, match="^purchase total mismatch$"):
        nubank_card.parse(target.read_bytes())


def rounded_iof(*, due="− R$ 27,00", iof="R$ 12,00", first="R$ 6,51"):
    return ["Data de vencimento: 09 JAN 2027", "Período vigente: 02 DEZ a 02 JAN", "Fatura anterior R$ 0,00",
            "Total de compras de todos os cartões, 02 DEZ a 02 JAN R$ 61,00", f"IOF de compras internacionais {iof}",
            f"Total a pagar {due}", "05 DEZ Loja Modelo R$ 61,00", f'05 DEZ IOF de "Loja A" {first}',
            '06 DEZ IOF de "Loja B" R$ 5,50', "07 DEZ Pagamento em 07 DEZ −R$ 100,00"]


@pytest.mark.parametrize(("change", "first_line", "closing"), [
    ({}, -650, 2700),                                                                # the lines add up to a cent more
    ({"due": "− R$ 26,99", "iof": "R$ 12,01", "first": "R$ 6,50"}, -651, 2699),  # or to a cent less
])
def test_a_cent_of_rounding_in_the_iof_follows_what_was_charged(monkeypatch, change, first_line, closing):
    monkeypatch.setattr(nubank_card, "extract_lines", lambda *_: rounded_iof(**change))
    parsed = nubank_card.parse(b"")
    amounts = {r["description_raw"]: r["amount_minor"] for r in parsed["rows"]}
    assert (amounts['IOF de "Loja A"'], amounts['IOF de "Loja B"']) == (first_line, -550)
    assert parsed["opening_balance_minor"] + sum(amounts.values()) == parsed["closing_balance_minor"] == closing


@pytest.mark.parametrize("change", [
    {"iof": "R$ 12,01"},                       # a cent is off, but not in the IOF
    {"due": "− R$ 27,03", "iof": "R$ 11,97"},  # more than a cent per line is not rounding
])
def test_other_differences_still_stop_the_invoice(monkeypatch, change):
    monkeypatch.setattr(nubank_card, "extract_lines", lambda *_: rounded_iof(**change))
    with pytest.raises(Quarantine, match="^invoice total mismatch$"):
        nubank_card.parse(b"")


def test_encrypted_pdf_is_read_in_memory(tmp_path, caplog):
    target = tmp_path / "encrypted.pdf"
    password_file = tmp_path / "password"
    secret = "outra-senha-sintetica"
    build(target, secret)
    password_file.write_text(secret + "\n", encoding="utf-8")
    pdf = target.read_bytes()
    parsed = nubank_card.parse(pdf, str(password_file))
    entries = {r["description_raw"]: r for r in parsed["rows"]}
    assert len(parsed["rows"]) == 10
    assert entries["Pagamento em 03 DEZ"]["amount_minor"] == 120000
    assert entries["Pagamento em 03 DEZ"]["posted_date"] == "2026-12-03"
    assert entries["Loja Modelo - Parcela 2/6"]["posted_date"] == "2027-01-02"
    assert entries["Assinatura Teste"]["amount_minor"] == -5490
    assert entries['IOF de "Assinatura Teste"']["amount_minor"] == -192
    assert entries["Estorno - Farmacia Ficticia"]["amount_minor"] == 4550
    assert secret not in repr(parsed) + caplog.text
    with pytest.raises(Quarantine, match="^encrypted pdf$"):
        nubank_card.parse(pdf)
    password_file.write_text("errada", encoding="utf-8")
    with pytest.raises(Quarantine, match="^encrypted pdf$"):
        nubank_card.parse(pdf, str(password_file))


@pytest.mark.parametrize(("lines", "reason"), [
    (["03 JAN", "**** 1234 Compra sem valor", "Total a pagar R$ 0,00"], "dated entry without amount"),
    (["03 JAN", "**** 1234 Compra R$ 1,00", "Total a pagar R$ 1,00"], "missing invoice total"),
])
def test_pdf_rejects_incomplete_invoice(monkeypatch, lines, reason):
    monkeypatch.setattr(nubank_card, "extract_lines", lambda *_: lines)
    with pytest.raises(Quarantine, match=f"^{reason}$"):
        nubank_card.parse(b"")


@pytest.mark.parametrize(("label", "expected_date", "source"), [
    ("Fechamento: 28 DEZ 2026 - Vencimento: 05 JAN 2027", "2026-12-28", "fechamento"),
    ("Período vigente de 01 DEZ a 28 DEZ", "2026-12-28", "período vigente"),
    ("Emissão: 02 JAN", "2027-01-02", "emissão"),
    ("", "2027-01-05", "vencimento"),
])
def test_closing_date_sources(label, expected_date, source):
    due, closing, closing_source = invoice.invoice_dates(["Vencimento:", "05 JAN 2027", label])
    assert due.isoformat() == "2027-01-05"
    assert closing.isoformat() == expected_date
    assert closing_source == source


def test_real_layout_ignores_next_invoice_closing():
    from finsync import invoice

    lines = [
        "FATURA 02 JAN 2027 EMISSÃO E ENVIO 02 JAN 2027",
        "Data de vencimento: 09 JAN 2027",
        "Período vigente: 02 DEZ a 02 JAN",
        "Fechamento da próxima fatura 02 FEV 2027",
    ]
    due, closing, source = invoice.invoice_dates(lines)
    assert (due.isoformat(), closing.isoformat(), source) == ("2027-01-09", "2027-01-02", "período vigente")
