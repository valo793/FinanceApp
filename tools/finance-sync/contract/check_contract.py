"""Finance Sync contract v1 checker and reference model.

Checks every fixture in docs/finance-sync/contracts against the JSON Schemas and the rules of
CONVENTIONS.md, runs the import cases through a minimal reference importer, and recomputes the
snapshot KPIs. It is the oracle for FS-01 (adapter), FS-02 (importer) and FS-04 (widget), not
production code: those implement the same rules and must reproduce the expected results.

    python tools/finance-sync/contract/check_contract.py            # check, exit 1 on any failure
    python tools/finance-sync/contract/check_contract.py --write    # regenerate derived fixtures
"""

from __future__ import annotations

import csv
import hashlib
import json
import re
import sys
import unicodedata
from datetime import date, datetime
from zoneinfo import ZoneInfo
from pathlib import Path

import jsonschema

ROOT = Path(__file__).resolve().parents[3]
CONTRACTS = ROOT / "docs" / "finance-sync" / "contracts"
FIXTURES = CONTRACTS / "fixtures"
GENERATED_AT = "2026-12-21T21:00:00Z"
NUBANK_HEADER = ["Data", "Valor", "Identificador", "Descrição"]
ADAPTER, ADAPTER_VERSION = "nubank_account_csv", "1.0.0"

FLOW_INCOME = {"income", "investment_income"}
SIGN = {
    "income": 1, "expense": -1, "refund": 1, "investment_contribution": -1,
    "investment_withdrawal": 1, "investment_income": 1,
    "transfer_internal": 0, "adjustment": 0, "card_payment": None,  # None: depends on account type
}
FORBIDDEN = {
    "description", "description_raw", "description_normalized", "merchant", "counterparty_name",
    "name", "notes", "cpf", "cnpj", "email", "account_number", "agency", "iban", "external_id",
    "fingerprint", "token", "key", "secret", "password",
}

# Adapter rules, in order: (rule_id, normalized prefix, kind, required sign).
NUBANK_RULES = [
    ("nubank.refund", "estorno", "refund", 1),
    ("nubank.card_payment", "pagamento de fatura", "card_payment", -1),
    ("nubank.rdb_in", "aplicacao rdb", "investment_contribution", -1),
    ("nubank.rdb_out", "resgate rdb", "investment_withdrawal", 1),
    ("nubank.debit", "compra no debito", "expense", -1),
    ("nubank.boleto", "pagamento de boleto", "expense", -1),
    ("nubank.pix_out", "transferencia enviada pelo pix", "expense", -1),
    ("nubank.pix_in", "transferencia recebida pelo pix", "income", 1),
    ("nubank.invest_in", "aplicacao ", "investment_contribution", -1),
    ("nubank.invest_out", "resgate ", "investment_withdrawal", 1),
    ("nubank.bdr_buy", "compra de bdr", "investment_contribution", -1),
    ("nubank.bdr_buy_returned", "compra de bdr", "investment_withdrawal", 1),
    ("nubank.bdr_sell", "venda de bdr", "investment_withdrawal", 1),
    ("nubank.etf_buy", "compra de etf", "investment_contribution", -1),
    ("nubank.etf_buy_returned", "compra de etf", "investment_withdrawal", 1),
    ("nubank.etf_sell", "venda de etf", "investment_withdrawal", 1),
    ("nubank.credit", "credito em conta", "refund", 1),
]


class Quarantine(Exception):
    pass


def sha(text: str | bytes) -> str:
    return hashlib.sha256(text.encode("utf-8") if isinstance(text, str) else text).hexdigest()


def normalize(text: str) -> str:
    decomposed = unicodedata.normalize("NFKD", text)
    stripped = "".join(c for c in decomposed if not unicodedata.combining(c))
    return " ".join(stripped.lower().split())


def load(path: Path):
    return json.loads(path.read_text(encoding="utf-8"))


def schema(name: str) -> jsonschema.Draft202012Validator:
    return jsonschema.Draft202012Validator(load(CONTRACTS / name), format_checker=jsonschema.FormatChecker())


def fingerprint(account_id, posted_date, amount_minor, currency, desc_norm) -> str:
    return sha(f"v1|{account_id}|{posted_date}|{amount_minor}|{currency}|{desc_norm}")


def entry_id(account_id, dedupe_key) -> str:
    return "ent_" + sha(f"v1|{account_id}|{dedupe_key}")[:32]


def idempotency_key(file_sha, adapter, adapter_version, account_id) -> str:
    return sha(f"v1|{file_sha}|{adapter}|{adapter_version}|{account_id}")


def parse_amount(text: str) -> int:
    if not re.fullmatch(r"-?\d+(\.\d{1,2})?", text):
        raise Quarantine(f"invalid amount {text!r}")
    negative = text.startswith("-")
    whole, _, frac = text.lstrip("-").partition(".")
    value = int(whole) * 100 + int((frac + "00")[:2])
    if value == 0:
        raise Quarantine("zero amount")
    return -value if negative else value


def parse_date(text: str) -> str:
    match = re.fullmatch(r"(\d{2})/(\d{2})/(\d{4})", text)
    if not match:
        raise Quarantine(f"invalid date {text!r}")
    try:
        return date(int(match[3]), int(match[2]), int(match[1])).isoformat()
    except ValueError as error:
        raise Quarantine(f"invalid date {text!r}") from error


def classify(desc_norm, amount, account_id, cfg):
    sign = 1 if amount > 0 else -1
    for rule in cfg["own_counterparties"]:
        if desc_norm.startswith(rule["prefix"]) and rule["account_id"] != account_id:
            return "transfer_internal", rule["account_id"], {"method": "rule", "rule_id": rule["rule_id"]}
    for rule_id, prefix, kind, required in NUBANK_RULES:
        if desc_norm.startswith(prefix) and sign == required:
            return kind, None, {"method": "rule", "rule_id": rule_id}
    return ("income" if sign > 0 else "expense"), None, {"method": "default", "rule_id": None}


def parse_nubank(path: Path, binding_id: str, cfg) -> dict:
    """Reference reading of a Nubank account-statement CSV into a canonical batch (all or nothing)."""
    binding = next(b for b in cfg["bindings"] if b["binding_id"] == binding_id)
    account_id = binding["account_id"]
    raw = path.read_bytes()
    file_sha = sha(raw)
    try:
        lines = raw.decode("utf-8").splitlines()
    except UnicodeDecodeError as error:
        raise Quarantine("not utf-8") from error
    if not lines or next(csv.reader([lines[0]])) != NUBANK_HEADER:
        raise Quarantine("unknown header")
    entries, occurrences, rows = [], {}, lines[1:]
    for number, line in enumerate(rows, start=1):
        cells = next(csv.reader([line]))
        if len(cells) != 4:
            raise Quarantine(f"row {number}: expected 4 cells")
        posted, amount = parse_date(cells[0]), parse_amount(cells[1])
        external_id = cells[2].strip() or None
        desc_raw = cells[3]
        desc_norm = normalize(desc_raw)
        fp = fingerprint(account_id, posted, amount, "BRL", desc_norm)
        occurrences[fp] = occurrences.get(fp, 0) + 1
        dedupe = f"ext:{external_id}" if external_id else f"fp:{fp}:{occurrences[fp]}"
        kind, counterparty, classification = classify(desc_norm, amount, account_id, cfg)
        entries.append({
            "entry_id": entry_id(account_id, dedupe), "dedupe_key": dedupe, "external_id": external_id,
            "fingerprint": fp, "occurrence": occurrences[fp], "posted_date": posted, "value_date": None,
            "amount_minor": amount, "kind": kind, "description_raw": desc_raw,
            "description_normalized": desc_norm, "counterparty_account_id": counterparty,
            "reverses_entry_id": None, "classification": classification,
            "provenance": {"file_sha256": file_sha, "row_number": number, "row_sha256": sha(line)},
        })
    link_refunds(entries)
    if not entries:
        raise Quarantine("no rows")
    dates = sorted(e["posted_date"] for e in entries)
    return finalize({
        "schema_version": 1, "format": "financeapp.import-batch",
        "idempotency_key": idempotency_key(file_sha, ADAPTER, ADAPTER_VERSION, account_id),
        "generated_at": GENERATED_AT, "owner_user_id": binding["owner_user_id"], "account_id": account_id,
        "account_type": binding["account_type"],
        "currency": "BRL", "minor_unit_exponent": 2, "timezone": "America/Sao_Paulo",
        "source": {"institution": "nubank", "adapter": ADAPTER, "adapter_version": ADAPTER_VERSION,
                   "file_sha256": file_sha, "binding_id": binding_id, "message_ref": None, "received_at": None},
        "statement": {"period_start": dates[0], "period_end": dates[-1], "period_source": "inferred_from_rows",
                      "opening_balance_minor": None, "closing_balance_minor": None},
        "entries": entries,
        "quality": {"rows_read": len(rows), "rows_accepted": len(entries), "rows_rejected": 0},
    })


def link_refunds(entries):
    """A refund reverses the latest earlier expense of the same amount whose text it repeats after 'estorno - '."""
    reversed_ids = set()
    for index, entry in enumerate(entries):
        if entry["kind"] != "refund":
            continue
        original_text = entry["description_normalized"].removeprefix("estorno - ")
        for candidate in reversed(entries[:index]):
            if (candidate["kind"] == "expense" and candidate["amount_minor"] == -entry["amount_minor"]
                    and candidate["description_normalized"] == original_text
                    and candidate["entry_id"] not in reversed_ids):
                entry["reverses_entry_id"] = candidate["entry_id"]
                reversed_ids.add(candidate["entry_id"])
                break


def finalize(batch: dict) -> dict:
    """Derives reconciliation, proposed_status and review_reasons from the entries and statement."""
    total = sum(e["amount_minor"] for e in batch["entries"])
    opening, closing = batch["statement"]["opening_balance_minor"], batch["statement"]["closing_balance_minor"]
    if opening is None or closing is None:
        rec = {"status": "not_available", "sum_minor": total, "computed_closing_minor": None,
               "expected_closing_minor": closing, "difference_minor": None}
    else:
        computed = opening + total
        rec = {"status": "reconciled" if computed == closing else "mismatch", "sum_minor": total,
               "computed_closing_minor": computed, "expected_closing_minor": closing,
               "difference_minor": closing - computed}
    reasons = []
    if rec["status"] == "mismatch":
        reasons.append("reconciliation_mismatch")
    if any(e["classification"]["method"] == "default" for e in batch["entries"]):
        reasons.append("unclassified_entry")
    if batch["quality"]["rows_rejected"] > 0:
        reasons.append("rejected_rows")
    batch["reconciliation"] = rec
    batch["proposed_status"] = "needs_review" if reasons else "ready"
    batch["review_reasons"] = reasons
    return batch


def batch_errors(batch: dict) -> list[str]:
    errors = [f"schema: {e.message}" for e in schema("import-batch.v1.schema.json").iter_errors(batch)]
    if errors:
        return errors
    account_id, seen = batch["account_id"], set()
    quality = batch["quality"]
    if quality["rows_accepted"] != len(batch["entries"]) or quality["rows_read"] != quality["rows_accepted"] + quality["rows_rejected"]:
        errors.append("quality counters do not match the entries")
    for e in batch["entries"]:
        where = e["entry_id"]
        fp = fingerprint(account_id, e["posted_date"], e["amount_minor"], batch["currency"], e["description_normalized"])
        if e["fingerprint"] != fp:
            errors.append(f"{where}: fingerprint")
        if normalize(e["description_raw"]) != e["description_normalized"]:
            errors.append(f"{where}: description_normalized")
        expected_key = f"ext:{e['external_id']}" if e["external_id"] else f"fp:{fp}:{e['occurrence']}"
        if e["dedupe_key"] != expected_key or e["entry_id"] != entry_id(account_id, expected_key):
            errors.append(f"{where}: dedupe_key/entry_id")
        if expected_key in seen:
            errors.append(f"{where}: duplicate dedupe_key in batch")
        seen.add(expected_key)
        sign = SIGN[e["kind"]]
        if sign and (e["amount_minor"] > 0) != (sign > 0):
            errors.append(f"{where}: sign of {e['kind']}")
        if e["kind"] == "card_payment" and (e["amount_minor"] > 0) != (batch["account_type"] == "credit_card"):
            errors.append(f"{where}: sign of card_payment on a {batch['account_type']} account")
        if (e["kind"] == "transfer_internal") != (e["counterparty_account_id"] is not None):
            errors.append(f"{where}: counterparty_account_id only and always for transfer_internal")
        if e["counterparty_account_id"] == account_id:
            errors.append(f"{where}: transfer to the same account")
        if e["provenance"]["file_sha256"] != batch["source"]["file_sha256"]:
            errors.append(f"{where}: provenance file")
    src = batch["source"]
    if batch["idempotency_key"] != idempotency_key(src["file_sha256"], src["adapter"], src["adapter_version"], account_id):
        errors.append("idempotency_key")
    expected = finalize(json.loads(json.dumps(batch)))
    for field in ("reconciliation", "proposed_status", "review_reasons"):
        if batch[field] != expected[field]:
            errors.append(f"{field}: expected {expected[field]}")
    return errors


def accounting_content(e) -> tuple:
    """Every field with an accounting effect: a stored entry whose key repeats with any of these changed is a conflict."""
    return (e["posted_date"], e["amount_minor"], e["kind"], e["counterparty_account_id"], e["reverses_entry_id"])


def covers_full_day(statement, day) -> bool:
    """A declared period covers each of its days; rows only prove the days strictly between the first and the last."""
    if statement["period_source"] == "declared":
        return statement["period_start"] <= day <= statement["period_end"]
    return statement["period_start"] < day < statement["period_end"]


class ReferenceImporter:
    """Minimal model of the FS-02 import rules: Bronze file dedupe, atomic batch, dedupe keys, transfer pairing."""

    def __init__(self):
        self.files, self.keys, self.entries, self.balances = set(), {}, {}, {}
        self.flows = {"income_minor": 0, "expenses_minor": 0}
        # Each domain transfer; "open" names the account whose own statement leg has not arrived yet.
        self.transfers = []

    def ingest_csv(self, path: Path, binding_id: str, cfg) -> dict:
        file_sha = sha(path.read_bytes())
        if file_sha in self.files:
            return {"status": "duplicate_file", "inserted": 0, "skipped": 0, "linked": 0}
        self.files.add(file_sha)
        try:
            batch = parse_nubank(path, binding_id, cfg)
        except Quarantine as reason:
            return {"status": "quarantined", "reason": str(reason), "inserted": 0, "skipped": 0, "linked": 0}
        return self.import_batch(batch)

    def import_batch(self, batch: dict) -> dict:
        if batch["idempotency_key"] in self.keys:
            return {**self.keys[batch["idempotency_key"]], "replayed": True}
        result = self._plan_and_apply(batch)
        self.keys[batch["idempotency_key"]] = result
        return result

    def _plan_and_apply(self, batch: dict) -> dict:
        account = batch["account_id"]
        if batch["proposed_status"] != "ready":
            return self._held(batch["review_reasons"])
        plan, skipped, claims = [], 0, {}
        for e in batch["entries"]:
            stored = self.entries.get((account, e["dedupe_key"]))
            content = accounting_content(e)
            if stored is not None:
                if stored["content"] != content:
                    return self._held(["duplicate_conflict"])
                # Without a bank id, "the same occurrence" is only provable when both files cover the whole day.
                if (e["external_id"] is None and stored["file"] != batch["source"]["file_sha256"]
                        and not (stored["full_day"] and covers_full_day(batch["statement"], e["posted_date"]))):
                    return self._held(["ambiguous_overlap"])
                skipped += 1
                continue
            action = ("insert", None)
            if e["kind"] == "transfer_internal":
                candidates = [i for i, t in enumerate(self.transfers) if t["open"] == account
                              and t["legs"].get(e["counterparty_account_id"]) == -e["amount_minor"]
                              and set(t["legs"]) == {account, e["counterparty_account_id"]}
                              and abs((date.fromisoformat(t["date"]) - date.fromisoformat(e["posted_date"])).days) <= 3]
                if len(candidates) > 1:
                    return self._held(["ambiguous_transfer"])
                if candidates:
                    claims[candidates[0]] = claims.get(candidates[0], 0) + 1
                    action = ("link", self.transfers[candidates[0]])
            plan.append((e, content, action))
        # Two legs of this batch may not both settle one pending transfer.
        if any(count > 1 for count in claims.values()):
            return self._held(["ambiguous_transfer"])
        inserted = linked = 0
        for e, content, (kind, transfer) in plan:
            self.entries[(account, e["dedupe_key"])] = {
                "content": content, "file": batch["source"]["file_sha256"],
                "full_day": covers_full_day(batch["statement"], e["posted_date"])}
            if kind == "link":
                transfer["open"] = None
                linked += 1
                continue
            inserted += 1
            self._add(account, e["amount_minor"])
            if e["kind"] == "transfer_internal":
                other = e["counterparty_account_id"]
                self._add(other, -e["amount_minor"])
                self.transfers.append({"legs": {account: e["amount_minor"], other: -e["amount_minor"]},
                                       "date": e["posted_date"], "open": other})
            else:
                self.flows_add(e)
        return {"status": "imported", "inserted": inserted, "skipped": skipped, "linked": linked}

    @staticmethod
    def _held(reasons) -> dict:
        return {"status": "pending_review", "reasons": reasons, "inserted": 0, "skipped": 0, "linked": 0}

    def _add(self, account, amount):
        self.balances[account] = self.balances.get(account, 0) + amount

    def flows_add(self, e):
        if e["kind"] in FLOW_INCOME:
            self.flows["income_minor"] += e["amount_minor"]
        elif e["kind"] in ("expense", "refund"):
            self.flows["expenses_minor"] -= e["amount_minor"]

    def totals(self) -> dict:
        return {"balance_delta_minor": dict(sorted(self.balances.items())), **self.flows,
                "result_minor": self.flows["income_minor"] - self.flows["expenses_minor"], "transfers": len(self.transfers)}


def run_cases(cfg) -> list[str]:
    errors = []
    for case in load(FIXTURES / "cases" / "import-cases.json")["cases"]:
        importer, results = ReferenceImporter(), []
        for step in case["steps"]:
            if "csv" in step:
                results.append(importer.ingest_csv(FIXTURES / step["csv"], step["binding"], cfg))
            else:
                results.append(importer.import_batch(load(FIXTURES / step["batch"])))
        got = [{k: r[k] for k in ("status", "inserted", "skipped", "linked")} for r in results]
        if got != case["expect"]["steps"]:
            errors.append(f"{case['id']}: steps {got} != {case['expect']['steps']}")
        totals = importer.totals()
        for field, value in case["expect"].get("totals", {}).items():
            if totals[field] != value:
                errors.append(f"{case['id']}: {field} {totals[field]} != {value}")
    return errors


def snapshot_errors(snap) -> list[str]:
    errors = [f"schema: {e.message}" for e in schema("mobile-snapshot.v1.schema.json").iter_errors(snap)]
    errors += [f"forbidden field {k}" for k in sorted(forbidden_keys(snap))]
    if errors:
        return errors
    accounts = {a["id"]: a for a in snap["accounts"]}
    if len(accounts) != len(snap["accounts"]):
        errors.append("duplicate account id")
    ids, transfer_sums = set(), {}
    for t in snap["transactions"]:
        if t["id"] in ids:
            errors.append(f"{t['id']}: duplicate id")
        ids.add(t["id"])
        account = accounts.get(t["account_id"])
        if account is None:
            errors.append(f"{t['id']}: unknown account")
            continue
        if t["date"] < account["opening_date"]:
            errors.append(f"{t['id']}: before opening_date")
        sign = SIGN[t["kind"]]
        if t["kind"] == "card_payment":
            sign = 1 if account["type"] == "credit_card" else -1
        if sign and (t["amount_minor"] > 0) != (sign > 0):
            errors.append(f"{t['id']}: sign of {t['kind']}")
        if "transfer_id" in t:
            if t["kind"] not in ("transfer_internal", "card_payment"):
                errors.append(f"{t['id']}: transfer_id on {t['kind']}")
            transfer_sums[t["transfer_id"]] = transfer_sums.get(t["transfer_id"], 0) + t["amount_minor"]
    errors += [f"{tid}: legs sum {total}" for tid, total in transfer_sums.items() if total != 0]
    if snap["period"]["start"] > snap["period"]["end"]:
        errors.append("period start after end")
    as_of = local_date(snap["data_as_of"])
    if datetime.fromisoformat(snap["generated_at"]) < datetime.fromisoformat(snap["data_as_of"]):
        errors.append("generated_at before data_as_of")
    errors += [f"{t['id']}: after data_as_of" for t in snap["transactions"] if t["date"] > as_of]
    sources = {}
    for source in snap["coverage"]["sources"]:
        if source["account_id"] not in accounts or source["account_id"] in sources:
            errors.append(f"coverage source {source['account_id']}: unknown or repeated account")
        if source["covered_through"] > as_of:
            errors.append(f"coverage source {source['account_id']}: source ahead of data_as_of")
        sources[source["account_id"]] = source
    if snap["coverage"]["complete"]:
        errors += coverage_gaps(snap, accounts, sources, as_of)
    if snap["positions_complete"] and any(p["stale"] for p in snap["positions"]):
        errors.append("positions_complete with a stale position")
    return errors


def local_date(timestamp: str) -> str:
    return datetime.fromisoformat(timestamp).astimezone(ZoneInfo("America/Sao_Paulo")).date().isoformat()


def coverage_gaps(snap, accounts, sources, as_of) -> list[str]:
    """coverage.complete is a claim the snapshot must prove: every account covered up to data_as_of, card spending included."""
    gaps = []
    for account in snap["accounts"]:
        source = sources.get(account["id"])
        if source is None:
            gaps.append(f"coverage complete without a source for {account['id']}")
        elif not account["reconciled"] or source["status"] == "unreconciled":
            gaps.append("coverage complete with an unreconciled account")
        elif source["covered_through"] < as_of:
            gaps.append(f"coverage complete with a source behind data_as_of ({account['id']})")
    legs = {}
    for t in snap["transactions"]:
        if "transfer_id" in t:
            legs.setdefault(t["transfer_id"], []).append(accounts[t["account_id"]]["type"] if t["account_id"] in accounts else None)
    for t in snap["transactions"]:
        if (t["kind"] == "card_payment" and accounts.get(t["account_id"], {}).get("type") != "credit_card"
                and "credit_card" not in legs.get(t.get("transfer_id"), [])):
            gaps.append(f"{t['id']}: coverage complete with a card payment whose card account is not in the snapshot")
    return gaps


def forbidden_keys(node) -> set[str]:
    if isinstance(node, dict):
        return {k for k in node if k in FORBIDDEN}.union(*(forbidden_keys(v) for v in node.values()))
    if isinstance(node, list):
        return set().union(*(forbidden_keys(v) for v in node))
    return set()


def kpis(snap) -> dict:
    """The widget's numbers (CONVENTIONS.md 5), in cents."""
    balances = {a["id"]: a["opening_balance_minor"] for a in snap["accounts"]}
    income = expenses = 0
    start, end = snap["period"]["start"], snap["period"]["end"]
    for t in snap["transactions"]:
        balances[t["account_id"]] += t["amount_minor"]
        if start <= t["date"] <= end:
            if t["kind"] in FLOW_INCOME:
                income += t["amount_minor"]
            elif t["kind"] in ("expense", "refund"):
                expenses -= t["amount_minor"]
    cash = sum(balances[a["id"]] for a in snap["accounts"] if a["include_in_net_worth"])
    net_worth = cash + sum(p["value_minor"] for p in snap["positions"]) if snap["positions_complete"] else None
    return {"balances_minor": balances, "cash_balance_minor": cash, "income_minor": income,
            "expenses_minor": expenses, "result_minor": income - expenses, "net_worth_minor": net_worth,
            "coverage_complete": snap["coverage"]["complete"]}


def check_snapshots() -> list[str]:
    errors, folder = [], FIXTURES / "snapshot"
    for name, expected in load(folder / "expected-kpis.json").items():
        snap = load(folder / name)
        problems = snapshot_errors(snap)
        if problems:
            errors.append(f"{name}: {problems}")
        elif kpis(snap) != expected:
            errors.append(f"{name}: kpis {kpis(snap)} != {expected}")
    for name, expected in load(folder / "invalid" / "expected-errors.json").items():
        problems = snapshot_errors(load(folder / "invalid" / name))
        if not any(expected in p for p in problems):
            errors.append(f"invalid/{name}: expected an error containing {expected!r}, got {problems}")
    return errors


def main() -> int:
    cfg = load(FIXTURES / "nubank" / "bindings.json")
    expected_batch = FIXTURES / "batches" / "nubank-conta-a-2026-12.json"
    if "--write" in sys.argv:
        batch = parse_nubank(FIXTURES / "nubank" / "extrato-conta-2026-12.csv", "nubank-conta-a", cfg)
        expected_batch.write_text(json.dumps(batch, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    failures = {}
    parsed = parse_nubank(FIXTURES / "nubank" / "extrato-conta-2026-12.csv", "nubank-conta-a", cfg)
    failures["nubank csv -> expected batch"] = [] if parsed == load(expected_batch) else ["parsed batch differs from fixture"]
    for path in sorted((FIXTURES / "batches").glob("*.json")):
        failures[f"batch {path.name}"] = batch_errors(load(path))
    invalid = FIXTURES / "batches" / "invalid"
    failures["invalid batches rejected"] = [
        f"{name}: expected an error containing {expected!r}, got {problems}"
        for name, expected in load(invalid / "expected-errors.json").items()
        for problems in [batch_errors(load(invalid / name))]
        if not any(expected in p for p in problems)
    ]
    failures["import cases"] = run_cases(cfg)
    failures["snapshots"] = check_snapshots()
    envelope_schema = schema("sync-envelope.v1.schema.json")
    failures["envelope schema"] = [
        f"{case['id']}: schema {'rejects' if valid else 'accepts'} it"
        for case in load(CONTRACTS / "crypto" / "vectors.v1.json")["cases"]
        # Structural rejections must already fail the schema; everything else is well-formed.
        for valid in [envelope_schema.is_valid(case["envelope"])]
        if valid == (case["expect"] in {"bad_tag", "bad_nonce", "unsupported_alg", "unsupported_envelope"})
    ]
    for check, problems in failures.items():
        print(("PASS " if not problems else "FAIL ") + check)
        for problem in problems:
            print("     " + problem)
    return 1 if any(failures.values()) else 0


if __name__ == "__main__":
    sys.exit(main())
