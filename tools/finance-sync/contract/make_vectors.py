"""Generates and checks the AES-256-GCM envelope test vectors (CONVENTIONS.md section 6).

The keys and nonces here are synthetic and public on purpose (derived from fixed labels), so the
vectors are reproducible byte for byte. Production keys come from a CSPRNG and never enter Git;
production nonces are random per file.

    python tools/finance-sync/contract/make_vectors.py           # check the committed vectors
    python tools/finance-sync/contract/make_vectors.py --write   # regenerate them
"""

from __future__ import annotations

import base64
import copy
import hashlib
import json
import sys
from pathlib import Path

from cryptography.exceptions import InvalidTag
from cryptography.hazmat.primitives.ciphers.aead import AESGCM

sys.path.insert(0, str(Path(__file__).resolve().parent))
from check_contract import snapshot_errors  # noqa: E402  (post-decryption payload validation)

ROOT = Path(__file__).resolve().parents[3]
CONTRACTS = ROOT / "docs" / "finance-sync" / "contracts"
VECTORS = CONTRACTS / "crypto" / "vectors.v1.json"
MAX_CIPHERTEXT = 1024 * 1024


def b64u(data: bytes) -> str:
    return base64.urlsafe_b64encode(data).rstrip(b"=").decode("ascii")


def unb64u(text: str) -> bytes:
    return base64.urlsafe_b64decode(text + "=" * (-len(text) % 4))


def derive(label: str, size: int) -> bytes:
    return hashlib.sha256(("financeapp-sync TEST ONLY " + label).encode()).digest()[:size]


def aad(kid: str, schema_version: int, revision: int) -> bytes:
    return f"financeapp.sync-envelope|v1|A256GCM|{kid}|{schema_version}|{revision}".encode("utf-8")


def seal(key: bytes, kid: str, nonce: bytes, plaintext: bytes, schema_version: int, revision: int) -> dict:
    sealed = AESGCM(key).encrypt(nonce, plaintext, aad(kid, schema_version, revision))
    return {"format": "financeapp.sync-envelope", "envelope_version": 1, "alg": "A256GCM", "kid": kid,
            "schema_version": schema_version, "revision": revision, "nonce": b64u(nonce),
            "ciphertext": b64u(sealed[:-16]), "tag": b64u(sealed[-16:])}


class Rejected(Exception):
    pass


def open_envelope(envelope: dict, keyring: dict[str, bytes]) -> dict:
    """Reference reader: every check the phone must make, in the same order."""
    if envelope.get("format") != "financeapp.sync-envelope" or envelope.get("envelope_version") != 1:
        raise Rejected("unsupported_envelope")
    if envelope.get("alg") != "A256GCM":
        raise Rejected("unsupported_alg")
    if envelope.get("schema_version") != 1:
        raise Rejected("unsupported_schema")
    revision = envelope.get("revision")
    if not isinstance(revision, int) or isinstance(revision, bool) or revision < 1:
        raise Rejected("bad_revision")
    key = keyring.get(envelope.get("kid"))
    if key is None:
        raise Rejected("unknown_kid")
    nonce, ciphertext, tag = (unb64u(envelope[f]) for f in ("nonce", "ciphertext", "tag"))
    if len(nonce) != 12:
        raise Rejected("bad_nonce")
    if len(tag) != 16:
        raise Rejected("bad_tag")
    if len(ciphertext) > MAX_CIPHERTEXT:
        raise Rejected("too_large")
    try:
        plaintext = AESGCM(key).decrypt(nonce, ciphertext + tag, aad(envelope["kid"], 1, revision))
    except InvalidTag as error:
        raise Rejected("auth_failed") from error
    payload = json.loads(plaintext.decode("utf-8"))
    if payload.get("schema_version") != envelope["schema_version"] or payload.get("revision") != revision:
        raise Rejected("header_payload_mismatch")
    if snapshot_errors(payload):
        raise Rejected("invalid_payload")
    return payload


def canonical(payload) -> str:
    return json.dumps(payload, ensure_ascii=False, separators=(",", ":"), sort_keys=True)


def accept(cache, envelope, keyring):
    """Reference cache update (anti-rollback): returns (new_cache, outcome). A rejection never touches the cache."""
    try:
        payload = open_envelope(envelope, keyring)
    except Rejected as reason:
        return cache, f"rejected:{reason}"
    if cache is not None:
        if payload["revision"] < cache["revision"]:
            return cache, "rejected:rollback"
        if payload["revision"] == cache["revision"]:
            return cache, ("unchanged" if canonical(payload) == cache["canonical"] else "rejected:same_revision_conflict")
    return {"revision": payload["revision"], "canonical": canonical(payload)}, "accepted"


def flip(text: str, index: int = 0) -> str:
    raw = bytearray(unb64u(text))
    raw[index] ^= 0x01
    return b64u(bytes(raw))


def build() -> dict:
    key, other_key = derive("key k-test-1", 32), derive("key k-test-2", 32)
    kid = "k-test-1"
    snapshot = json.loads((CONTRACTS / "fixtures" / "snapshot" / "valid-2026-12.json").read_text(encoding="utf-8"))
    plaintext = canonical(snapshot).encode("utf-8")
    nonce = derive("nonce 1", 12)
    good = seal(key, kid, nonce, plaintext, 1, 142)

    def variant(**changes):
        env = copy.deepcopy(good)
        env.update(changes)
        return env

    def body(**changes) -> bytes:
        return canonical({**copy.deepcopy(snapshot), **changes}).encode("utf-8")

    rotated = body(revision=143)
    other_goals = body(goals=[{"id": "goal_res1", "metric": "net_worth", "target_minor": 2000000}])
    leaked = copy.deepcopy(snapshot)
    leaked["accounts"][0]["account_number"] = "00000-0"
    mismatch_payload = body(revision=141)
    cases = [
        {"id": "V01-valid", "envelope": good, "expect": "ok"},
        {"id": "V02-rotated-key-next-revision", "envelope": seal(other_key, "k-test-2", derive("nonce 2", 12), rotated, 1, 143), "expect": "ok"},
        {"id": "V03-ciphertext-bit-flip", "envelope": variant(ciphertext=flip(good["ciphertext"], 10)), "expect": "auth_failed"},
        {"id": "V04-tag-bit-flip", "envelope": variant(tag=flip(good["tag"], 15)), "expect": "auth_failed"},
        {"id": "V05-nonce-bit-flip", "envelope": variant(nonce=flip(good["nonce"], 0)), "expect": "auth_failed"},
        {"id": "V06-revision-raised-in-header", "envelope": variant(revision=999), "expect": "auth_failed"},
        {"id": "V07-kid-swapped-to-other-known-key", "envelope": variant(kid="k-test-2"), "expect": "auth_failed"},
        {"id": "V08-unknown-kid", "envelope": variant(kid="k-revoked"), "expect": "unknown_kid"},
        {"id": "V09-truncated-tag", "envelope": variant(tag=b64u(unb64u(good["tag"])[:12])), "expect": "bad_tag"},
        {"id": "V10-short-nonce", "envelope": variant(nonce=b64u(nonce[:8])), "expect": "bad_nonce"},
        {"id": "V11-alg-downgrade-none", "envelope": variant(alg="none"), "expect": "unsupported_alg"},
        {"id": "V12-envelope-version-2", "envelope": variant(envelope_version=2), "expect": "unsupported_envelope"},
        {"id": "V13-header-payload-revision-mismatch", "envelope": seal(key, kid, derive("nonce 3", 12), mismatch_payload, 1, 142), "expect": "header_payload_mismatch"},
        {"id": "V14-ciphertext-truncated", "envelope": variant(ciphertext=b64u(unb64u(good["ciphertext"])[:-1])), "expect": "auth_failed"},
        {"id": "V15-same-revision-other-payload", "envelope": seal(key, kid, derive("nonce 4", 12), other_goals, 1, 142), "expect": "ok"},
        {"id": "V16-authenticated-forbidden-field", "envelope": seal(key, kid, derive("nonce 5", 12), canonical(leaked).encode(), 1, 142), "expect": "invalid_payload"},
        {"id": "V17-rotated-key-same-revision-other-payload", "envelope": seal(other_key, "k-test-2", derive("nonce 6", 12), other_goals, 1, 142), "expect": "ok"},
    ]
    sequences = [
        {"id": "S01-upgrade-across-rotation", "steps": ["V01-valid", "V02-rotated-key-next-revision"], "expect": ["accepted", "accepted"], "final_revision": 143},
        {"id": "S02-rollback-after-rotation", "steps": ["V02-rotated-key-next-revision", "V01-valid"], "expect": ["accepted", "rejected:rollback"], "final_revision": 143},
        {"id": "S03-identical-replay", "steps": ["V01-valid", "V01-valid"], "expect": ["accepted", "unchanged"], "final_revision": 142},
        {"id": "S04-same-revision-other-payload", "steps": ["V01-valid", "V15-same-revision-other-payload"], "expect": ["accepted", "rejected:same_revision_conflict"], "final_revision": 142},
        {"id": "S05-same-revision-after-rotation", "steps": ["V01-valid", "V17-rotated-key-same-revision-other-payload"], "expect": ["accepted", "rejected:same_revision_conflict"], "final_revision": 142},
        {"id": "S06-bad-files-keep-cache", "steps": ["V01-valid", "V03-ciphertext-bit-flip", "V16-authenticated-forbidden-field", "V13-header-payload-revision-mismatch"],
         "expect": ["accepted", "rejected:auth_failed", "rejected:invalid_payload", "rejected:header_payload_mismatch"], "final_revision": 142},
    ]
    return {
        "comment": "SYNTHETIC TEST VECTORS. Keys are public on purpose and must never protect real data.",
        "aad_template": "financeapp.sync-envelope|v1|A256GCM|<kid>|<schema_version>|<revision>",
        "keyring": {"k-test-1": b64u(key), "k-test-2": b64u(other_key)},
        "plaintext_sha256": {"V01-valid": hashlib.sha256(plaintext).hexdigest(), "V02-rotated-key-next-revision": hashlib.sha256(rotated).hexdigest()},
        "encrypt_check": {"kid": kid, "nonce": good["nonce"], "schema_version": 1, "revision": 142,
                          "plaintext_b64u": b64u(plaintext), "ciphertext": good["ciphertext"], "tag": good["tag"]},
        "cases": cases,
        "sequences": sequences,
    }


def check(vectors: dict) -> list[str]:
    keyring = {kid: unb64u(k) for kid, k in vectors["keyring"].items()}
    errors = []
    for case in vectors["cases"]:
        try:
            open_envelope(case["envelope"], keyring)
            outcome = "ok"
        except Rejected as reason:
            outcome = str(reason)
        if outcome != case["expect"]:
            errors.append(f"{case['id']}: {outcome} != {case['expect']}")
    envelopes = {case["id"]: case["envelope"] for case in vectors["cases"]}
    for sequence in vectors["sequences"]:
        cache, outcomes = None, []
        for step in sequence["steps"]:
            cache, outcome = accept(cache, envelopes[step], keyring)
            outcomes.append(outcome)
        if outcomes != sequence["expect"] or cache["revision"] != sequence["final_revision"]:
            errors.append(f"{sequence['id']}: {outcomes}, revision {cache['revision']}")
    if build() != vectors:
        errors.append("committed vectors differ from a fresh build")
    return errors


def main() -> int:
    if "--write" in sys.argv:
        VECTORS.parent.mkdir(parents=True, exist_ok=True)
        VECTORS.write_text(json.dumps(build(), indent=2) + "\n", encoding="utf-8")
    errors = check(json.loads(VECTORS.read_text(encoding="utf-8")))
    print("PASS python vectors" if not errors else "FAIL python vectors")
    for error in errors:
        print("     " + error)
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())
