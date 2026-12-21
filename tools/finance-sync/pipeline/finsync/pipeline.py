"""One pipeline run: mailbox -> Bronze -> Silver -> Gold, idempotent at every step.

- fetch: lists messages since (cursor - recovery window), skips the ones already in the manifest, retries transient
  mailbox errors with exponential backoff, and only then advances the cursor. Auth errors stop the run.
- process: every `pending` file is routed to exactly one configured binding (sender + file name), parsed (Silver)
  and turned into a batch (Gold). Anything unexpected quarantines the file; nothing is imported from it.
- reprocess: puts quarantined files (or one sha256) back to `pending` and processes them with the current config.
"""

from __future__ import annotations

import json
import os
import re
import time
from datetime import datetime, timezone
from pathlib import Path
from typing import Callable

from . import layers
from .bronze import Bronze, run_lock
from .canonical import Quarantine, sha256_hex
from .mail import Attachment, MailAuthError, MailSource, MailUnavailable, Message

DEFAULT_LIMITS = {
    "max_bytes": 5 * 1024 * 1024,
    "extensions": [".csv"],
    "mime_types": ["text/csv", "text/plain", "application/csv", "application/vnd.ms-excel", "application/octet-stream"],
}


def load_config(path: Path) -> dict:
    cfg = json.loads(path.read_text(encoding="utf-8"))
    if "bindings_file" in cfg:
        rules = json.loads((path.parent / cfg["bindings_file"]).read_text(encoding="utf-8"))
        cfg.setdefault("bindings", rules["bindings"])
        cfg.setdefault("own_counterparties", rules["own_counterparties"])
    cfg["root"] = str((path.parent / cfg.get("root", "state")).resolve())
    return cfg


def utc_iso(ms: int) -> str:
    return datetime.fromtimestamp(ms / 1000, timezone.utc).isoformat(timespec="seconds").replace("+00:00", "Z")


class Pipeline:
    def __init__(self, cfg: dict, mail: MailSource | None = None, clock: Callable[[], str] | None = None,
                 sleep: Callable[[float], None] = time.sleep):
        self.cfg, self.mail, self.sleep = cfg, mail, sleep
        self.clock = clock or (lambda: datetime.now(timezone.utc).isoformat(timespec="seconds").replace("+00:00", "Z"))
        self.root = Path(cfg["root"])
        self.limits = {**DEFAULT_LIMITS, **cfg.get("limits", {})}
        self.bindings = {b["binding_id"]: b for b in cfg["bindings"]}

    # entry points ---------------------------------------------------------------------------
    def run(self) -> dict:
        with run_lock(self.root):
            bronze = Bronze(self.root)
            try:
                fetched = self._fetch(bronze)
                processed = self._process(bronze)
                return {"fetched": fetched, "processed": processed}
            finally:
                bronze.close()

    def reprocess(self, sha: str | None = None) -> dict:
        with run_lock(self.root):
            bronze = Bronze(self.root)
            try:
                targets = [bronze.file(sha)] if sha else bronze.files("quarantined")
                for row in targets:
                    if row is None:
                        raise KeyError(sha)
                    if row["status"] == "gold":
                        continue  # a batch already exists; its idempotency key makes a resubmission a replay
                    if not row["stored"]:
                        continue  # over the size limit: the bytes were never kept
                    bronze.set_file(row["sha256"], status="pending", reason=None)
                return {"processed": self._process(bronze)}
            finally:
                bronze.close()

    def drop(self, path: Path, binding_id: str) -> dict:
        """Manual drop of a statement file for a named binding (no e-mail): message_ref stays null."""
        if binding_id not in self.bindings:
            raise KeyError(binding_id)
        content = path.read_bytes()
        message = Message(f"drop:{sha256_hex(content)}", "", "", 0, (Attachment(path.name, "text/csv", content),))
        with run_lock(self.root):
            bronze = Bronze(self.root)
            try:
                outcomes = bronze.ingest(message, self._check)
                for o in outcomes:
                    if o["outcome"] == "new":
                        bronze.set_file(o["sha256"], binding_id=binding_id)
                return {"ingested": outcomes, "processed": self._process(bronze)}
            finally:
                bronze.close()

    def status(self) -> dict:
        bronze = Bronze(self.root)
        try:
            files = [dict(r) for r in bronze.files()]
            counts: dict[str, int] = {}
            for f in files:
                counts[f["status"]] = counts.get(f["status"], 0) + 1
            return {"cursor": bronze.cursor(), "files": counts,
                    "quarantined": [{"sha256": f["sha256"], "reason": f["reason"]} for f in files if f["status"] == "quarantined"]}
        finally:
            bronze.close()

    # steps ----------------------------------------------------------------------------------
    def _retry(self, call):
        attempts = self.cfg.get("mail", {}).get("attempts", 4)
        delay = self.cfg.get("mail", {}).get("backoff_seconds", 2.0)
        for attempt in range(1, attempts + 1):
            try:
                return call()
            except MailAuthError:
                raise
            except MailUnavailable:
                if attempt == attempts:
                    raise
                self.sleep(delay * 2 ** (attempt - 1))

    def _fetch(self, bronze: Bronze) -> list[dict]:
        if self.mail is None:
            return []
        window_ms = int(self.cfg.get("mail", {}).get("recovery_window_hours", 72) * 3600 * 1000)
        since = max(0, bronze.cursor() - window_ms)
        newest, out = bronze.cursor(), []
        for key in sorted(self._retry(lambda: list(self.mail.list_since(since)))):
            if bronze.has_message(key):
                continue
            message = self._retry(lambda: self.mail.fetch(key))
            out += [{"message_key": key, **o} for o in bronze.ingest(message, self._check)]
            newest = max(newest, message.internal_date_ms)
        bronze.advance_cursor(newest)
        return out

    def _check(self, att) -> str | None:
        """Declared properties only; the content itself is untrusted and is checked by the adapter."""
        if len(att.content) > self.limits["max_bytes"]:
            return f"too large ({len(att.content)} bytes)"
        if not att.content:
            return "empty attachment"
        if os.path.splitext(att.filename.lower())[1] not in self.limits["extensions"]:
            return f"unexpected extension {os.path.splitext(att.filename)[1]!r}"
        if att.mime_type.split(";")[0].strip().lower() not in self.limits["mime_types"]:
            return f"unexpected mime type {att.mime_type!r}"
        return None

    def _route(self, sender: str, filename: str) -> dict:
        matches = [r["binding_id"] for r in self.cfg.get("routes", [])
                   if sender in [s.lower() for s in r["senders"]] and re.fullmatch(r["filename_pattern"], filename)]
        if len(matches) != 1:
            raise Quarantine("no binding for sender and file name" if not matches else "ambiguous binding")
        if matches[0] not in self.bindings:
            raise Quarantine(f"route names unknown binding {matches[0]}")
        return self.bindings[matches[0]]

    def _process(self, bronze: Bronze) -> list[dict]:
        pending = bronze.files("pending")
        if not pending:
            return []
        jobs, results = [], []
        for row in pending:
            try:
                binding = self.bindings.get(row["binding_id"]) if row["binding_id"] else self._route(row["sender"], row["filename"])
                if binding is None:
                    raise Quarantine(f"unknown binding {row['binding_id']}")
                if binding["adapter"] not in layers.ADAPTERS:
                    raise Quarantine(f"no adapter {binding['adapter']}")
            except Quarantine as reason:
                bronze.set_file(row["sha256"], status="quarantined", reason=str(reason))
                results.append({"sha256": row["sha256"], "status": "quarantined", "reason": str(reason)})
                continue
            jobs.append({"sha256": row["sha256"], "path": bronze.path_of(row["sha256"]), "binding": binding})
        if not jobs:
            return results
        silver_dir, gold_dir = self.root / "silver", self.root / "gold"
        gold_dir.mkdir(parents=True, exist_ok=True)
        spark = layers.spark_session(self.cfg, self.root)
        try:
            outcome = layers.silver(spark, jobs, silver_dir)
            good = [j for j in jobs if outcome.get(j["sha256"]) is None]
            rows = layers.gold_rows(spark, silver_dir, [j["sha256"] for j in good])
        finally:
            spark.stop()
        for job in jobs:
            sha = job["sha256"]
            reason = outcome.get(sha, "not read by spark")
            if reason is None:
                try:
                    batch = self._gold(bronze, job, rows[sha], gold_dir)
                except Quarantine as error:
                    reason = str(error)
            if reason is not None:
                bronze.set_file(sha, status="quarantined", reason=reason, binding_id=job["binding"]["binding_id"])
                results.append({"sha256": sha, "status": "quarantined", "reason": reason})
                continue
            bronze.set_file(sha, status="gold", reason=None, binding_id=job["binding"]["binding_id"],
                            adapter_version=batch["source"]["adapter_version"], idempotency_key=batch["idempotency_key"])
            results.append({"sha256": sha, "status": "gold", "idempotency_key": batch["idempotency_key"],
                            "proposed_status": batch["proposed_status"], "entries": len(batch["entries"])})
        return results

    def _gold(self, bronze: Bronze, job: dict, rows: list[dict], gold_dir: Path) -> dict:
        message = bronze.message_of(job["sha256"])
        from_mail = not message["message_key"].startswith("drop:")
        batch = layers.build_batch(
            rows, job["binding"], self.cfg, job["sha256"], self.clock(),
            message["message_ref"] if from_mail else None,
            utc_iso(message["internal_date_ms"]) if from_mail else None)
        target = gold_dir / f"{batch['idempotency_key']}.json"
        if target.exists():
            return json.loads(target.read_text(encoding="utf-8"))  # written once; a rerun never changes it
        report = {"idempotency_key": batch["idempotency_key"], "file_sha256": job["sha256"],
                  "binding_id": job["binding"]["binding_id"], "quality": batch["quality"],
                  "reconciliation": batch["reconciliation"], "proposed_status": batch["proposed_status"],
                  "review_reasons": batch["review_reasons"],
                  "kinds": _count(e["kind"] for e in batch["entries"]),
                  "classification": _count(e["classification"]["method"] for e in batch["entries"])}
        _write_atomic(gold_dir / f"{batch['idempotency_key']}.report.json", report)
        _write_atomic(target, batch)
        return batch


def _count(values) -> dict:
    out: dict[str, int] = {}
    for v in values:
        out[v] = out.get(v, 0) + 1
    return dict(sorted(out.items()))


def _write_atomic(path: Path, data: dict) -> None:
    temp = path.with_suffix(".tmp")
    temp.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    os.replace(temp, path)
