"""One pipeline run: mailbox -> Bronze -> Silver -> Gold, idempotent at every step.

- fetch: lists messages since (cursor - recovery window), skips the ones already in the manifest, retries transient
  mailbox errors with exponential backoff, and only then advances the source's cursor, never past the clock.
  Auth errors stop the run.
- process: every `pending` delivery is checked again (size, extension, MIME) and routed to exactly one configured
  binding (sender + file name); each (file, binding) job is parsed (Silver) and turned into a batch (Gold).
  Anything unexpected quarantines the delivery or the job; nothing is imported from it.
- reprocess: puts quarantined deliveries and jobs (or those of one sha256) back to `pending` and processes them
  with the current config.
"""

from __future__ import annotations

import json
import os
import re
import time
from datetime import datetime, timezone
from pathlib import Path
from typing import Callable

from . import layers, nubank, nubank_card
from .bronze import Bronze, run_lock
from .canonical import Quarantine, sha256_hex
from .mail import Attachment, MailAuthError, MailSource, MailUnavailable, Message

DEFAULT_LIMITS = {
    "max_bytes": 5 * 1024 * 1024,
    "extensions": [".csv", ".pdf"],
    "mime_types": ["text/csv", "text/plain", "application/csv", "application/vnd.ms-excel", "application/octet-stream",
                   "application/pdf"],
}


def load_config(path: Path) -> dict:
    cfg = json.loads(path.read_text(encoding="utf-8"))
    if "bindings_file" in cfg:
        rules = json.loads((path.parent / cfg["bindings_file"]).read_text(encoding="utf-8"))
        cfg.setdefault("bindings", rules["bindings"])
        cfg.setdefault("own_counterparties", rules["own_counterparties"])
    cfg["root"] = str((path.parent / cfg.get("root", "state")).resolve())
    for binding in cfg["bindings"]:
        if binding.get("password_file"):
            binding["password_file"] = str((path.parent / binding["password_file"]).absolute())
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
                deliveries = [d for d in bronze.deliveries("quarantined") if sha in (None, d["sha256"])]
                jobs = [j for j in bronze.jobs("quarantined") if sha in (None, j["sha256"])]
                if sha and not deliveries and not jobs and not any(j["sha256"] == sha for j in bronze.jobs()):
                    raise KeyError(sha)
                # A gold job stays closed (its idempotency key makes a resubmission a replay), unless the caller names
                # the file and its adapter has a new version since: that is a new key, so a new batch.
                if sha:
                    jobs += [j for j in bronze.jobs("gold") if j["sha256"] == sha and self._adapter_changed(j)]
                for delivery in deliveries:
                    bronze.set_delivery(delivery, status="pending", reason=None)
                for job in jobs:
                    bronze.set_job(job["sha256"], job["binding_id"], status="pending", reason=None)
                return {"processed": self._process(bronze)}
            finally:
                bronze.close()

    def _adapter_changed(self, job) -> bool:
        adapter = layers.ADAPTERS.get(self.bindings.get(job["binding_id"], {}).get("adapter"))
        return adapter is not None and adapter.ADAPTER_VERSION != job["adapter_version"]

    def drop(self, path: Path, binding_id: str) -> dict:
        """Manual drop of a statement file for a named binding (no e-mail): message_ref stays null."""
        if binding_id not in self.bindings:
            raise KeyError(binding_id)
        content = path.read_bytes()
        key = f"drop:{sha256_hex(f'{sha256_hex(content)}|{binding_id}')}"
        mime = "application/pdf" if path.suffix.lower() == ".pdf" else "text/csv"
        message = Message(key, "", "", 0, (Attachment(path.name, mime, content),))
        with run_lock(self.root):
            bronze = Bronze(self.root)
            try:
                outcomes = bronze.ingest(message, self._check, binding_id=binding_id)
                return {"ingested": outcomes, "processed": self._process(bronze)}
            finally:
                bronze.close()

    def status(self) -> dict:
        bronze = Bronze(self.root)
        try:
            items = bronze.items()
            counts: dict[str, int] = {}
            for item in items:
                counts[item["status"]] = counts.get(item["status"], 0) + 1
            return {"cursors": bronze.cursors(), "files": counts,
                    "quarantined": [{"sha256": i["sha256"], "binding_id": i["binding_id"], "reason": i["reason"]}
                                    for i in items if i["status"] == "quarantined"]}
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
        name = self.mail.cursor_name
        # A receive time ahead of the clock (bad clock, forged header) must not push the window past real mail.
        now_ms = int(datetime.fromisoformat(self.clock().replace("Z", "+00:00")).timestamp() * 1000)
        since = max(0, bronze.cursor(name) - window_ms)
        newest, out = bronze.cursor(name), []
        for key in sorted(self._retry(lambda: list(self.mail.list_since(since)))):
            if bronze.has_message(key):
                continue
            message = self._retry(lambda: self.mail.fetch(key))
            out += [{"message_key": key, **o} for o in bronze.ingest(message, self._check)]
            newest = max(newest, min(message.internal_date_ms, now_ms))
        bronze.advance_cursor(name, newest)
        return out

    def _check(self, filename: str, mime_type: str, size: int) -> str | None:
        """Declared properties only; the content itself is untrusted and is checked by the adapter."""
        if size > self.limits["max_bytes"]:
            return f"too large ({size} bytes)"
        if not size:
            return "empty attachment"
        extension = os.path.splitext(filename.lower())[1]
        if extension not in self.limits["extensions"]:
            return f"unexpected extension {os.path.splitext(filename)[1]!r}"
        mime = mime_type.split(";")[0].strip().lower()
        if mime not in self.limits["mime_types"] or (extension == ".pdf") != (mime == "application/pdf"):
            return f"unexpected mime type {mime_type!r}"
        return None

    def _route(self, sender: str, filename: str) -> dict:
        matches = [r["binding_id"] for r in self.cfg.get("routes", [])
                   if sender in [s.lower() for s in r["senders"]] and re.fullmatch(r["filename_pattern"], filename)]
        if len(matches) != 1:
            raise Quarantine("no binding for sender and file name" if not matches else "ambiguous binding")
        if matches[0] not in self.bindings:
            raise Quarantine(f"route names unknown binding {matches[0]}")
        return self.bindings[matches[0]]

    def _route_pending(self, bronze: Bronze) -> list[dict]:
        """Each pending delivery, checked again with the current limits, joins the job of its bytes and binding."""
        results = []
        for delivery in bronze.deliveries("pending"):
            try:
                reason = self._check(delivery["filename"], delivery["mime_type"], delivery["size"])
                if reason is not None:
                    raise Quarantine(reason)
                if not delivery["stored"]:
                    raise Quarantine("bytes not kept")
                binding = (self.bindings.get(delivery["binding_id"]) if delivery["binding_id"]
                           else self._route(delivery["sender"], delivery["filename"]))
                if binding is None:
                    raise Quarantine(f"unknown binding {delivery['binding_id']}")
                self._check_binding(binding, delivery["filename"])
            except Quarantine as reason:
                bronze.set_delivery(delivery, status="quarantined", reason=str(reason))
                results.append({"sha256": delivery["sha256"], "filename": delivery["filename"],
                                "status": "quarantined", "reason": str(reason)})
                continue
            bronze.route(delivery, binding["binding_id"])
        return results

    @staticmethod
    def _check_binding(binding: dict, filename: str) -> None:
        extension = Path(filename).suffix.lower()
        if binding["adapter"] == nubank_card.ADAPTER:
            if extension != ".pdf":
                raise Quarantine("PDF binding requires .pdf")
            if binding["account_type"] != "credit_card":
                raise Quarantine("PDF binding requires credit_card")
        elif binding["adapter"] == nubank.ADAPTER and extension == ".pdf":
            raise Quarantine("CSV binding requires CSV")

    def _process(self, bronze: Bronze) -> list[dict]:
        results = self._route_pending(bronze)
        jobs = []
        for row in bronze.jobs("pending"):
            binding = self.bindings.get(row["binding_id"])
            try:
                if binding is None:
                    raise Quarantine(f"unknown binding {row['binding_id']}")
                if binding["adapter"] not in layers.ADAPTERS:
                    raise Quarantine(f"no adapter {binding['adapter']}")
                self._check_binding(binding, row["filename"])
            except Quarantine as error:
                reason = str(error)
                bronze.set_job(row["sha256"], row["binding_id"], status="quarantined", reason=reason)
                results.append({"sha256": row["sha256"], "binding_id": row["binding_id"], "status": "quarantined", "reason": reason})
                continue
            jobs.append({"job_id": layers.job_id(row["sha256"], row["binding_id"]), "sha256": row["sha256"],
                         "path": bronze.path_of(row["sha256"]), "binding": binding, "message_key": row["first_message_key"]})
        if not jobs:
            return results
        silver_dir, gold_dir = self.root / "silver", self.root / "gold"
        gold_dir.mkdir(parents=True, exist_ok=True)
        spark = layers.spark_session(self.cfg, self.root)
        try:
            outcome = layers.silver(spark, jobs, silver_dir)
            rows = layers.gold_rows(spark, silver_dir, [j for j in jobs if outcome.get(j["job_id"]) is None])
        finally:
            spark.stop()
        for job in jobs:
            sha, binding_id = job["sha256"], job["binding"]["binding_id"]
            reason = outcome.get(job["job_id"], "not read by spark")
            if reason is None:
                try:
                    batch = self._gold(bronze, job, rows[job["job_id"]], gold_dir)
                except Quarantine as error:
                    reason = str(error)
            if reason is not None:
                bronze.set_job(sha, binding_id, status="quarantined", reason=reason)
                results.append({"sha256": sha, "binding_id": binding_id, "status": "quarantined", "reason": reason})
                continue
            bronze.set_job(sha, binding_id, status="gold", reason=None,
                           adapter_version=batch["source"]["adapter_version"], idempotency_key=batch["idempotency_key"])
            results.append({"sha256": sha, "binding_id": binding_id, "status": "gold", "idempotency_key": batch["idempotency_key"],
                            "proposed_status": batch["proposed_status"], "entries": len(batch["entries"])})
        return results

    def _gold(self, bronze: Bronze, job: dict, rows: list[dict], gold_dir: Path) -> dict:
        message = bronze.message(job["message_key"])
        from_mail = not message["message_key"].startswith("drop:")
        batch = layers.build_batch(
            rows, job["binding"], self.cfg, job["sha256"], self.clock(),
            message["message_ref"] if from_mail else None,
            utc_iso(message["internal_date_ms"]) if from_mail else None,
            job.get("balances", (None, None)))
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
