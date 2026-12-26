"""Pure rules of contract v1 (CONVENTIONS.md 1-4): hashing, normalisation, identity, classification, finalisation.

Written independently of tools/finance-sync/contract/check_contract.py, which stays the oracle the tests compare with.
"""

from __future__ import annotations

import hashlib
import unicodedata

CURRENCY = "BRL"
FLOW_SIGN = {
    "income": 1, "expense": -1, "refund": 1, "investment_contribution": -1,
    "investment_withdrawal": 1, "investment_income": 1,
}


class Quarantine(Exception):
    """The file cannot produce a batch; it is kept in Bronze with this reason and nothing is imported."""


def sha256_hex(data: str | bytes) -> str:
    return hashlib.sha256(data.encode("utf-8") if isinstance(data, str) else data).hexdigest()


def normalize(text: str) -> str:
    decomposed = unicodedata.normalize("NFKD", text)
    stripped = "".join(c for c in decomposed if not unicodedata.combining(c))
    return " ".join(stripped.lower().split())


def fingerprint(account_id: str, posted_date: str, amount_minor: int, desc_norm: str) -> str:
    return sha256_hex(f"v1|{account_id}|{posted_date}|{amount_minor}|{CURRENCY}|{desc_norm}")


def dedupe_key(external_id: str | None, fp: str, occurrence: int) -> str:
    return f"ext:{external_id}" if external_id else f"fp:{fp}:{occurrence}"


def entry_id(account_id: str, key: str) -> str:
    return "ent_" + sha256_hex(f"v1|{account_id}|{key}")[:32]


def idempotency_key(file_sha: str, adapter: str, adapter_version: str, account_id: str) -> str:
    return sha256_hex(f"v1|{file_sha}|{adapter}|{adapter_version}|{account_id}")


def classify(desc_norm: str, amount_minor: int, account_id: str, rules: dict) -> tuple[str, str | None, dict]:
    """Returns (kind, counterparty_account_id, classification). Own-account rules win over institution rules."""
    sign = 1 if amount_minor > 0 else -1
    for rule in rules["own_counterparties"]:
        if desc_norm.startswith(rule["prefix"]) and rule["account_id"] != account_id:
            return "transfer_internal", rule["account_id"], {"method": "rule", "rule_id": rule["rule_id"]}
    for rule in rules["institution"]:
        matches = rule["contains"] in desc_norm if "contains" in rule else desc_norm.startswith(rule["prefix"])
        if matches and sign == rule["sign"]:
            return rule["kind"], None, {"method": "rule", "rule_id": rule["rule_id"]}
    return ("income" if sign > 0 else "expense"), None, {"method": "default", "rule_id": None}


def link_refunds(entries: list[dict]) -> None:
    """A refund reverses the latest earlier expense of the same amount whose text it repeats after 'estorno - '."""
    taken: set[str] = set()
    for index, entry in enumerate(entries):
        if entry["kind"] != "refund":
            continue
        original = entry["description_normalized"].removeprefix("estorno - ")
        for candidate in reversed(entries[:index]):
            if (candidate["kind"] == "expense" and candidate["amount_minor"] == -entry["amount_minor"]
                    and candidate["description_normalized"] == original and candidate["entry_id"] not in taken):
                entry["reverses_entry_id"] = candidate["entry_id"]
                taken.add(candidate["entry_id"])
                break


def finalize(batch: dict) -> dict:
    """Derives reconciliation, proposed_status and review_reasons from the entries, statement and quality."""
    total = sum(e["amount_minor"] for e in batch["entries"])
    opening = batch["statement"]["opening_balance_minor"]
    closing = batch["statement"]["closing_balance_minor"]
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
