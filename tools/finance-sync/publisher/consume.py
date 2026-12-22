"""Simulated phone: reads latest.enc from a staging git repository and accepts it the way the widget must (FS-03).

    python -I tools/finance-sync/publisher/consume.py --repo <bare repo> --key <key file> --cache <cache.json> [--branch main]

Checks, in order: envelope schema and limits, kid in the keyring, AES-256-GCM tag with the header as AAD, payload
header equal to the envelope header, the contract's snapshot rules (oracle), then anti-rollback against the cache.
Prints the decision and the KPIs; never prints the payload. Synthetic keys only.
"""

import argparse
import base64
import hashlib
import json
import subprocess
import sys
from pathlib import Path

from cryptography.hazmat.primitives.ciphers.aead import AESGCM

REPO = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(REPO / "tools" / "finance-sync" / "contract"))
import check_contract as oracle  # noqa: E402


def b64u(text: str) -> bytes:
    return base64.urlsafe_b64decode(text + "=" * (-len(text) % 4))


def consume(raw: bytes, keyring: dict, cache: dict) -> tuple[str, dict | None]:
    try:
        envelope = json.loads(raw)
    except ValueError:
        return "rejected: envelope", None
    if not oracle.schema("sync-envelope.v1.schema.json").is_valid(envelope):
        return "rejected: envelope", None
    key = keyring.get(envelope["kid"])
    if key is None:
        return "rejected: unknown kid", None
    aad = f"financeapp.sync-envelope|v1|A256GCM|{envelope['kid']}|{envelope['schema_version']}|{envelope['revision']}".encode()
    try:
        plain = AESGCM(key).decrypt(b64u(envelope["nonce"]), b64u(envelope["ciphertext"]) + b64u(envelope["tag"]), aad)
    except Exception:
        return "rejected: authentication", None
    snap = json.loads(plain)
    if (snap.get("schema_version"), snap.get("revision")) != (envelope["schema_version"], envelope["revision"]):
        return "rejected: header mismatch", None
    problems = oracle.snapshot_errors(snap)
    if problems:
        return f"rejected: invalid_payload {problems[:3]}", None
    digest = hashlib.sha256(plain).hexdigest()
    if "revision" in cache:
        if snap["revision"] < cache["revision"]:
            return "rejected: rollback", None
        if snap["revision"] == cache["revision"]:
            return ("noop", snap) if digest == cache["sha256"] else ("rejected: same revision, other payload", None)
    cache.update({"revision": snap["revision"], "sha256": digest})
    return "accepted", snap


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--repo", required=True)
    parser.add_argument("--key", required=True, type=Path)
    parser.add_argument("--kid", default="k-staging-1")
    parser.add_argument("--cache", required=True, type=Path)
    parser.add_argument("--branch", default="main")
    args = parser.parse_args()
    raw = subprocess.run(["git", "--git-dir", args.repo, "show", f"{args.branch}:latest.enc"], check=True, capture_output=True).stdout
    cache = json.loads(args.cache.read_text()) if args.cache.exists() else {}
    decision, snap = consume(raw, {args.kid: b64u(args.key.read_text().strip())}, cache)
    out = {"decision": decision}
    if snap is not None:
        kpis = oracle.kpis(snap)
        out |= {"revision": snap["revision"], "transactions": len(snap["transactions"]),
                **{k: kpis[k] for k in ("income_minor", "expenses_minor", "result_minor", "cash_balance_minor", "net_worth_minor", "coverage_complete")}}
        args.cache.write_text(json.dumps(cache))
    print(json.dumps(out))
    return 0 if decision in ("accepted", "noop") else 1


if __name__ == "__main__":
    sys.exit(main())
