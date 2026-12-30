"""FS-01 gate: e-mail -> Bronze idempotent, Silver/Gold on PySpark local[N], quarantine and reprocessing.

Synthetic fixtures only (docs/finance-sync/contracts/fixtures/nubank). The oracle is
tools/finance-sync/contract/check_contract.py.
"""

from __future__ import annotations

import copy
import json
import sys
from pathlib import Path

import pytest

from finsync import canonical, nubank
from finsync.bronze import AlreadyRunning, Bronze, run_lock
from finsync.mail import Attachment, EmlDirMailSource, FakeMailSource, GmailMailSource, MailAuthError, MailUnavailable, Message
from finsync.pipeline import Pipeline, utc_iso

REPO = Path(__file__).resolve().parents[4]
FIXTURES = REPO / "docs" / "finance-sync" / "contracts" / "fixtures"
sys.path.insert(0, str(REPO / "tools" / "finance-sync" / "contract"))
import check_contract as oracle  # noqa: E402

SENDER = "extratos@example.test"
NOW = "2026-12-21T21:00:00Z"
DAY_MS = 24 * 3600 * 1000
T0 = 1_766_000_000_000


def csv_bytes(name: str) -> bytes:
    return (FIXTURES / "nubank" / name).read_bytes()


def config(tmp_path: Path, routes=None) -> dict:
    rules = json.loads((FIXTURES / "nubank" / "bindings.json").read_text(encoding="utf-8"))
    return {
        "root": str(tmp_path / "state"),
        "bindings": rules["bindings"], "own_counterparties": rules["own_counterparties"],
        "routes": routes if routes is not None else [
            {"binding_id": "nubank-conta-a", "senders": [SENDER], "filename_pattern": r"nubank-conta-a.*\.csv"},
            {"binding_id": "nubank-conta-c", "senders": [SENDER], "filename_pattern": r"nubank-conta-c.*\.csv"},
        ],
        "spark": {"master": "local[2]", "driver_memory": "512m"},
        "mail": {"recovery_window_hours": 72, "attempts": 3, "backoff_seconds": 2.0},
    }


def message(key: str, filename: str, content: bytes, sender=SENDER, at=T0, mime="text/csv") -> Message:
    return Message(key, f"<{key}@mail.example.test>", sender, at, (Attachment(filename, mime, content),))


def gold_files(cfg) -> dict[str, str]:
    folder = Path(cfg["root"]) / "gold"
    return {p.name: p.read_text(encoding="utf-8") for p in sorted(folder.glob("*.json")) if not p.name.endswith(".report.json")} if folder.exists() else {}


def by_status(cfg) -> dict[str, list[dict]]:
    bronze = Bronze(Path(cfg["root"]))
    try:
        out: dict[str, list[dict]] = {}
        for row in bronze.items():
            out.setdefault(row["status"], []).append(row)
        return out
    finally:
        bronze.close()


def without_delivery(batch: dict) -> dict:
    batch = copy.deepcopy(batch)
    batch["generated_at"] = NOW
    batch["source"]["message_ref"] = batch["source"]["received_at"] = None
    return batch


# ---- pure adapter, no Spark ---------------------------------------------------------------------

@pytest.mark.parametrize("name", ["extrato-conta-2026-12.csv", "sem-identificador-repeticao.csv",
                                  "sem-identificador-sobreposto.csv", "sobreposto-2026-12-15_2027-01-05.csv",
                                  "correcao-mesmo-id.csv"])
def test_adapter_rows_match_the_oracle(name):
    cfg = oracle.load(FIXTURES / "nubank" / "bindings.json")
    expected = oracle.parse_nubank(FIXTURES / "nubank" / name, "nubank-conta-a", cfg)["entries"]
    rows = nubank.parse(csv_bytes(name))
    assert [(r["posted_date"], r["amount_minor"], r["external_id"], r["description_normalized"], r["row_sha256"])
            for r in rows] == [(e["posted_date"], e["amount_minor"], e["external_id"], e["description_normalized"],
                                e["provenance"]["row_sha256"]) for e in expected]


@pytest.mark.parametrize("name,reason", [("malformado.csv", "row 1: invalid date"),
                                         ("cabecalho-desconhecido.csv", "unknown header")])
def test_adapter_quarantines_bad_files(name, reason):
    with pytest.raises(canonical.Quarantine, match=reason):
        nubank.parse(csv_bytes(name))


def test_adapter_quarantines_a_line_the_csv_module_cannot_read():
    # A field over csv's size limit (131072 chars) but well inside the attachment limit.
    huge = "x" * 200_000
    for raw, reason in [(f"Data,Valor,Identificador,Descrição\n01/12/2026,-1.00,,{huge}\n", "row 1: unreadable csv"),
                        (f"Data,Valor,Identificador,{huge}\n01/12/2026,-1.00,,x\n", "header: unreadable csv")]:
        with pytest.raises(canonical.Quarantine, match=reason):
            nubank.parse(raw.encode())


def test_adapter_rejects_binary_and_bad_encoding():
    for raw, reason in [(b"\xff\xfe\x00D", "not utf-8"), ("Data,Valor,Identificador,Descrição\n\x00".encode(), "binary")]:
        with pytest.raises(canonical.Quarantine, match=reason):
            nubank.parse(raw)


# ---- Spark: Gold equals the committed contract fixture --------------------------------------------

def test_manual_drop_gold_equals_contract_fixture(tmp_path):
    cfg = config(tmp_path)
    source = tmp_path / "extrato.csv"
    source.write_bytes(csv_bytes("extrato-conta-2026-12.csv"))
    result = Pipeline(cfg, clock=lambda: NOW).drop(source, "nubank-conta-a")
    assert [r["status"] for r in result["processed"]] == ["gold"]
    [(name, text)] = gold_files(cfg).items()
    expected = json.loads((FIXTURES / "batches" / "nubank-conta-a-2026-12.json").read_text(encoding="utf-8"))
    assert json.loads(text) == expected
    assert oracle.batch_errors(json.loads(text)) == []
    silver = list((Path(cfg["root"]) / "silver").glob("file_sha256=*/job=*/part-0.parquet"))
    assert len(silver) == 1
    import pyarrow.parquet as pq
    # Snappy makes Spark load a native library from /tmp, which is noexec in the container.
    assert pq.ParquetFile(silver[0]).metadata.row_group(0).column(0).compression == "UNCOMPRESSED"


# ---- Spark: the e-mail scenarios of the gate ------------------------------------------------------

def test_mail_to_gold_idempotent_with_quarantine_and_reprocessing(tmp_path):
    cfg = config(tmp_path)
    mailbox = FakeMailSource([
        message("m1", "nubank-conta-a-2026-12.csv", csv_bytes("extrato-conta-2026-12.csv")),
        message("m2", "nubank-conta-a-malformado.csv", csv_bytes("malformado.csv"), at=T0 + 1),
        message("m3", "nubank-conta-a-outro.csv", csv_bytes("cabecalho-desconhecido.csv"), at=T0 + 2),
        message("m4", "nubank-conta-a-2026-12.pdf", b"%PDF-1.7 synthetic", mime="application/pdf", at=T0 + 3),
        message("m5", "nubank-conta-c-cafe.csv", csv_bytes("sem-identificador-sobreposto.csv"),
                sender="desconhecido@example.test", at=T0 + 4),
        message("m6", "nubank-conta-a-cafe.csv", csv_bytes("sem-identificador-repeticao.csv"), at=T0 + 5),
    ])
    pipeline = Pipeline(cfg, mail=mailbox, clock=lambda: NOW, sleep=lambda s: None)

    first = pipeline.run()
    assert len(first["fetched"]) == 6
    files = by_status(cfg)
    assert len(files["gold"]) == 2
    reasons = {f["filename"]: f["reason"] for f in files["quarantined"]}
    assert reasons == {
        "nubank-conta-a-malformado.csv": "row 1: invalid date '31/02/2026'",   # format error, whole file
        "nubank-conta-a-outro.csv": "unknown header",
        "nubank-conta-a-2026-12.pdf": "no binding for sender and file name",
        "nubank-conta-c-cafe.csv": "no binding for sender and file name",     # sender not configured
    }
    gold = {json.loads(t)["source"]["file_sha256"]: json.loads(t) for n, t in gold_files(cfg).items() if not n.endswith(".report.json")}
    assert len(gold) == 2

    # Legitimate repetition: two identical coffees on 03/12 (one with a double space) are occurrences 1 and 2.
    coffees = gold[canonical.sha256_hex(csv_bytes("sem-identificador-repeticao.csv"))]
    assert [(e["posted_date"], e["occurrence"]) for e in coffees["entries"]] == [("2026-12-03", 1), ("2026-12-03", 2), ("2026-12-04", 1)]
    assert len({e["entry_id"] for e in coffees["entries"]}) == 3
    assert coffees["source"]["message_ref"] == canonical.sha256_hex("<m6@mail.example.test>")
    oracle_cfg = oracle.load(FIXTURES / "nubank" / "bindings.json")
    for content_name, batch in [("sem-identificador-repeticao.csv", coffees),
                                ("extrato-conta-2026-12.csv", gold[canonical.sha256_hex(csv_bytes("extrato-conta-2026-12.csv"))])]:
        assert oracle.batch_errors(batch) == []
        assert without_delivery(batch) == oracle.parse_nubank(FIXTURES / "nubank" / content_name, "nubank-conta-a", oracle_cfg)
    snapshot = gold_files(cfg)

    # Same messages again (recovery window re-lists them): nothing new in Bronze, Gold untouched.
    second = pipeline.run()
    assert second == {"fetched": [], "processed": []}
    assert gold_files(cfg) == snapshot

    # Same bytes under another name in a new e-mail: Bronze recognises the sha256.
    mailbox.add(message("m7", "nubank-conta-a-reenvio.csv", csv_bytes("reenvio-renomeado.csv"), at=T0 + DAY_MS))
    third = pipeline.run()
    assert [f["outcome"] for f in third["fetched"]] == ["duplicate_file"]
    assert third["processed"] == [] and gold_files(cfg) == snapshot

    # Reprocessing: the operator adds the missing route; quarantined files run again with the new config.
    cfg["routes"].append({"binding_id": "nubank-conta-c", "senders": ["desconhecido@example.test"],
                          "filename_pattern": r"nubank-conta-c.*\.csv"})
    again = Pipeline(cfg, mail=mailbox, clock=lambda: NOW).reprocess()
    status = {r["sha256"]: r["status"] for r in again["processed"]}
    assert status[canonical.sha256_hex(csv_bytes("sem-identificador-sobreposto.csv"))] == "gold"
    assert status[canonical.sha256_hex(csv_bytes("malformado.csv"))] == "quarantined"
    pdf = next(r for r in again["processed"] if r["sha256"] == canonical.sha256_hex(b"%PDF-1.7 synthetic"))
    assert pdf["reason"] == "no binding for sender and file name"
    after = by_status(cfg)
    assert len(after["gold"]) == 3 and len(after["quarantined"]) == 3
    batches_after = {n: t for n, t in gold_files(cfg).items() if n in snapshot}
    assert batches_after == snapshot  # existing batches are written once

    # Reprocessing again changes nothing.
    final = gold_files(cfg)
    Pipeline(cfg, mail=mailbox, clock=lambda: "2030-01-01T00:00:00Z").reprocess()
    assert gold_files(cfg) == final


def test_deliveries_and_accounts_are_handled_one_by_one(tmp_path):
    cfg = config(tmp_path)
    statement = csv_bytes("extrato-conta-2026-12.csv")
    coffees = csv_bytes("sem-identificador-repeticao.csv")
    huge = ("Data,Valor,Identificador,Descrição\n01/12/2026,-1.00,,%s\n" % ("x" * 200_000)).encode()
    mailbox = FakeMailSource([
        message("m1", "nubank-conta-a-2026-12.csv", statement, mime="application/zip"),  # rejected copy first
        message("m2", "nubank-conta-a-2026-12.csv", statement, at=T0 + 1),               # then a valid copy
        message("m3", "nubank-conta-a-grande.csv", huge, at=T0 + 2),                     # csv module limit
        message("m4", "nubank-conta-a-cafe.csv", coffees, mime="application/zip", at=T0 + 3),
    ])
    first = Pipeline(cfg, mail=mailbox, clock=lambda: NOW).run()
    assert [f["outcome"] for f in first["fetched"]] == ["quarantined", "duplicate_file", "new", "quarantined"]
    status = {(r["sha256"], r.get("binding_id")): r for r in first["processed"]}
    assert status[(canonical.sha256_hex(statement), "nubank-conta-a")]["status"] == "gold"
    assert status[(canonical.sha256_hex(huge), "nubank-conta-a")]["reason"].startswith("row 1: unreadable csv")
    rejected = {d["filename"]: d["reason"] for d in by_status(cfg)["quarantined"] if d["kind"] == "delivery"}
    assert rejected == {"nubank-conta-a-2026-12.csv": "unexpected mime type 'application/zip'",
                        "nubank-conta-a-cafe.csv": "unexpected mime type 'application/zip'"}

    # The same bytes are also a statement for another account: one batch per account.
    source = tmp_path / "extrato.csv"
    source.write_bytes(statement)
    drop = Pipeline(cfg, clock=lambda: NOW).drop(source, "nubank-conta-c")
    [other] = drop["processed"]
    assert other["status"] == "gold" and other["binding_id"] == "nubank-conta-c"
    assert other["idempotency_key"] != status[(canonical.sha256_hex(statement), "nubank-conta-a")]["idempotency_key"]
    assert len(gold_files(cfg)) == 2

    # Reprocessing checks MIME, extension and size again: the rejected copies stay out.
    before = gold_files(cfg)
    again = Pipeline(cfg, clock=lambda: NOW).reprocess()
    assert {r["filename"]: r["reason"] for r in again["processed"] if "filename" in r} == rejected
    assert gold_files(cfg) == before
    assert not any(json.loads(t)["source"]["file_sha256"] == canonical.sha256_hex(coffees) for t in before.values())


# ---- mailbox state, no Spark -----------------------------------------------------------------------

def test_transient_errors_back_off_and_auth_errors_stop(tmp_path):
    cfg = config(tmp_path)
    mailbox = FakeMailSource([Message("m1", "<m1@x>", SENDER, T0)])
    mailbox.fail_next = [MailUnavailable("503"), MailUnavailable("503")]
    sleeps: list[float] = []
    result = Pipeline(cfg, mail=mailbox, sleep=sleeps.append).run()
    assert sleeps == [2.0, 4.0] and len(result["fetched"]) == 0
    assert Pipeline(cfg).status()["cursors"] == {"fake": T0}

    mailbox.add(Message("m2", "<m2@x>", SENDER, T0 + DAY_MS))
    mailbox.fail_next = [MailAuthError("401")]
    with pytest.raises(MailAuthError):
        Pipeline(cfg, mail=mailbox, sleep=sleeps.append).run()
    assert sleeps == [2.0, 4.0]  # no retry on auth
    assert Pipeline(cfg).status()["cursors"] == {"fake": T0}  # cursor did not move

    mailbox.fail_next = [MailUnavailable("x")] * 3
    with pytest.raises(MailUnavailable):
        Pipeline(cfg, mail=mailbox, sleep=lambda s: None).run()
    assert Pipeline(cfg).status()["cursors"] == {"fake": T0}


def test_late_message_inside_recovery_window_is_caught_up(tmp_path):
    cfg = config(tmp_path)
    mailbox = FakeMailSource([Message("m1", "<m1@x>", SENDER, T0 + 2 * DAY_MS)])
    Pipeline(cfg, mail=mailbox).run()
    mailbox.add(Message("late", "<late@x>", SENDER, T0))          # delivered late, older timestamp
    mailbox.add(Message("ancient", "<old@x>", SENDER, T0 - 30 * DAY_MS))  # outside the 72 h window
    Pipeline(cfg, mail=mailbox).run()
    bronze = Bronze(Path(cfg["root"]))
    assert bronze.has_message("late") and not bronze.has_message("ancient")
    bronze.close()


def test_a_receive_time_ahead_of_the_clock_does_not_move_the_cursor_past_real_mail(tmp_path):
    cfg = config(tmp_path)
    now = T0 + DAY_MS
    mailbox = FakeMailSource([Message("future", "<f@x>", SENDER, T0 + 400 * DAY_MS)])
    Pipeline(cfg, mail=mailbox, clock=lambda: utc_iso(now)).run()
    assert Pipeline(cfg).status()["cursors"] == {"fake": now}
    mailbox.add(Message("real", "<r@x>", SENDER, T0))  # inside the window of the real time
    Pipeline(cfg, mail=mailbox, clock=lambda: utc_iso(now)).run()
    bronze = Bronze(Path(cfg["root"]))
    assert bronze.has_message("real")
    bronze.close()


def test_eml_receive_time_comes_from_the_server_and_each_source_has_its_cursor(tmp_path):
    from email.message import EmailMessage
    folder = tmp_path / "mails"
    folder.mkdir()
    msg = EmailMessage()
    msg["Received"] = "from mx.example.test by caixa.example.test; Mon, 21 Dec 2026 10:00:00 -0300"
    msg["From"], msg["Message-ID"], msg["Date"] = SENDER, "<e1@x>", "Fri, 01 Jan 2099 00:00:00 +0000"
    msg.set_content("synthetic")
    (folder / "1.eml").write_bytes(msg.as_bytes())
    source = EmlDirMailSource(folder)
    [key] = source.list_since(0)
    assert source.fetch(key).internal_date_ms == 1_797_858_000_000  # 21/12/2026 13:00 UTC, not 2099
    cfg = config(tmp_path)
    Pipeline(cfg, mail=source, clock=lambda: NOW).run()
    Pipeline(cfg, mail=FakeMailSource([Message("m1", "<m1@x>", SENDER, T0)]), clock=lambda: NOW).run()
    assert Pipeline(cfg).status()["cursors"] == {source.cursor_name: 1_797_858_000_000, "fake": T0}


def test_overlapping_runs_are_refused(tmp_path):
    cfg = config(tmp_path)
    with run_lock(Path(cfg["root"])):
        with pytest.raises(AlreadyRunning):
            Pipeline(cfg, mail=FakeMailSource()).run()
    Pipeline(cfg, mail=FakeMailSource()).run()  # released afterwards


def test_oversized_attachment_is_quarantined_without_keeping_bytes(tmp_path):
    cfg = config(tmp_path)
    cfg["limits"] = {"max_bytes": 64}
    big = b"Data,Valor,Identificador,Descri\xc3\xa7\xc3\xa3o\n" + b"01/12/2026,-1.00,,x\n" * 10
    Pipeline(cfg, mail=FakeMailSource([message("m1", "nubank-conta-a.csv", big)])).run()
    [row] = by_status(cfg)["quarantined"]
    assert row["reason"].startswith("too large") and row["stored"] == 0
    assert not Bronze(Path(cfg["root"])).path_of(row["sha256"]).exists()


# ---- Gmail adapter over a fake service ---------------------------------------------------------------

class _Req:
    def __init__(self, result):
        self.result = result

    def execute(self):
        if isinstance(self.result, Exception):
            raise self.result
        return self.result


class _HttpError(Exception):
    def __init__(self, status):
        super().__init__(status)
        self.resp = type("R", (), {"status": status})()


class _FakeGmail:
    """Same call shape as googleapiclient's gmail v1 resource."""

    def __init__(self, pages, messages, attachments, error=None):
        self.pages, self.msgs, self.atts, self.error, self.queries = pages, messages, attachments, error, []

    def users(self):
        return self

    def messages(self):
        return self

    def attachments(self):
        return self

    def list(self, userId, q, pageToken=None):
        self.queries.append(q)
        return _Req(self.error or self.pages[pageToken])

    def get(self, userId, id=None, format=None, messageId=None):
        return _Req(self.atts[id] if messageId else self.msgs[id])


def test_gmail_adapter_maps_pages_headers_and_attachments():
    import base64
    data = base64.urlsafe_b64encode(csv_bytes("extrato-conta-2026-12.csv")).decode().rstrip("=")
    service = _FakeGmail(
        pages={None: {"messages": [{"id": "a"}], "nextPageToken": "p2"}, "p2": {"messages": [{"id": "b"}]}},
        messages={"a": {"internalDate": str(T0), "payload": {
            "headers": [{"name": "From", "value": "Extratos <Extratos@Example.test>"}, {"name": "Message-ID", "value": "<a@x>"}],
            "parts": [{"mimeType": "text/plain", "body": {"size": 3}},
                      {"filename": "nubank-conta-a.csv", "mimeType": "text/csv", "body": {"attachmentId": "att1"}}]}}},
        attachments={"att1": {"data": data}})
    gmail = GmailMailSource(service, query="from:extratos@example.test has:attachment")
    assert gmail.list_since(T0) == ["a", "b"]
    assert service.queries[0] == f"from:extratos@example.test has:attachment after:{T0 // 1000}"
    msg = gmail.fetch("a")
    assert (msg.sender, msg.message_id_header, msg.internal_date_ms) == ("extratos@example.test", "<a@x>", T0)
    assert msg.attachments == (Attachment("nubank-conta-a.csv", "text/csv", csv_bytes("extrato-conta-2026-12.csv")),)
    fresh = _FakeGmail(pages={None: {"messages": [{"id": "a"}]}}, messages={}, attachments={})
    assert GmailMailSource(fresh, query="label:x has:attachment").list_since(0) == ["a"]
    assert fresh.queries == ["label:x has:attachment"]  # Gmail returns nothing for after:0
    inline = _FakeGmail(pages={}, messages={"c": {"internalDate": str(T0), "payload": {
        "headers": [{"name": "From", "value": "extratos@example.test"}],
        "parts": [{"filename": "nubank-conta-c.csv", "mimeType": "text/csv", "body": {"data": data}},
                  {"filename": "vazio.csv", "mimeType": "text/csv", "body": {"size": 0}}]}}}, attachments={})
    assert GmailMailSource(inline, query="q").fetch("c").attachments == (
        Attachment("nubank-conta-c.csv", "text/csv", csv_bytes("extrato-conta-2026-12.csv")),)
    with pytest.raises(MailAuthError):
        GmailMailSource(_FakeGmail({}, {}, {}, error=_HttpError(401))).list_since(0)
    with pytest.raises(MailUnavailable):
        GmailMailSource(_FakeGmail({}, {}, {}, error=_HttpError(503))).list_since(0)


def test_investment_lines_of_the_account_statement_are_ready(tmp_path):
    statement = ("Data,Valor,Identificador,Descrição\n"
                 "14/12/2026,1000.00,inv-1,Transferência recebida pelo Pix - PESSOA FICTICIA\n"
                 "14/12/2026,-300.00,inv-2,Compra de BDR - FICT34\n"
                 "15/12/2026,20.00,inv-3,Compra de BDR - FICT34\n"
                 "16/12/2026,-500.00,inv-4,Aplicação CDB\n"
                 "17/12/2026,5.00,inv-5,Crédito em conta\n").encode()
    cfg = config(tmp_path, routes=[{"binding_id": "nubank-conta-a", "senders": [SENDER],
                                    "filename_pattern": r"NU_\d+_\d{2}[A-Z]{3}\d{4}_\d{2}[A-Z]{3}\d{4}[.]csv"}])
    name = "NU_123456789_01DEZ2026_29DEZ2026.csv"
    result = Pipeline(cfg, mail=FakeMailSource([message("inv", name, statement)]), clock=lambda: NOW).run()
    assert [p["proposed_status"] for p in result["processed"]] == ["ready"]
    [batch] = [json.loads(text) for text in gold_files(cfg).values()]
    assert [(e["kind"], e["amount_minor"]) for e in batch["entries"]] == [
        ("income", 100000), ("investment_contribution", -30000), ("investment_withdrawal", 2000),
        ("investment_contribution", -50000), ("refund", 500)]
    path = tmp_path / name
    path.write_bytes(statement)
    expected = oracle.parse_nubank(path, "nubank-conta-a", oracle.load(FIXTURES / "nubank" / "bindings.json"))
    assert [e["kind"] for e in batch["entries"]] == [e["kind"] for e in expected["entries"]]
