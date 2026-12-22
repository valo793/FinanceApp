"""Bronze: immutable attachment bytes addressed by sha256 plus a SQLite manifest.

- messages: a message is ingested once.
- blobs: the bytes, kept once per sha256 whatever the name or how many e-mails carry them.
- deliveries: one row per attachment of a message (name, MIME, sender, size). Each delivery is checked and routed
  on its own, so a rejected copy never hides a later valid copy of the same bytes.
- jobs: one processing unit per (sha256, binding): the same bytes can be a statement for two accounts.
- cursor: one per mail source (provider + mailbox).

Nothing here deletes or marks e-mails.
"""

from __future__ import annotations

import os
import sqlite3
from contextlib import contextmanager
from datetime import datetime, timezone
from pathlib import Path

from .canonical import sha256_hex

SCHEMA = """
CREATE TABLE IF NOT EXISTS messages (
    message_key TEXT PRIMARY KEY, message_ref TEXT NOT NULL, sender TEXT NOT NULL,
    internal_date_ms INTEGER NOT NULL, attachments INTEGER NOT NULL, ingested_at TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS blobs (sha256 TEXT PRIMARY KEY, size INTEGER NOT NULL, stored INTEGER NOT NULL);
CREATE TABLE IF NOT EXISTS deliveries (
    message_key TEXT NOT NULL REFERENCES messages(message_key), part_index INTEGER NOT NULL,
    filename TEXT NOT NULL, mime_type TEXT NOT NULL, size INTEGER NOT NULL, sha256 TEXT NOT NULL REFERENCES blobs(sha256),
    sender TEXT NOT NULL, binding_id TEXT,
    status TEXT NOT NULL CHECK (status IN ('pending', 'routed', 'quarantined')), reason TEXT, updated_at TEXT NOT NULL,
    PRIMARY KEY (message_key, part_index));
CREATE TABLE IF NOT EXISTS jobs (
    sha256 TEXT NOT NULL REFERENCES blobs(sha256), binding_id TEXT NOT NULL,
    first_message_key TEXT NOT NULL, filename TEXT NOT NULL,
    status TEXT NOT NULL CHECK (status IN ('pending', 'gold', 'quarantined')),
    reason TEXT, adapter_version TEXT, idempotency_key TEXT, import_status TEXT, updated_at TEXT NOT NULL,
    PRIMARY KEY (sha256, binding_id));
CREATE TABLE IF NOT EXISTS cursor (name TEXT PRIMARY KEY, value INTEGER NOT NULL);
"""


def now_iso() -> str:
    return datetime.now(timezone.utc).isoformat(timespec="seconds").replace("+00:00", "Z")


class AlreadyRunning(Exception):
    pass


@contextmanager
def run_lock(root: Path):
    """Exclusive, non-blocking lock on root/run.lock: a second run (timer overlap, manual run) refuses to start."""
    root.mkdir(parents=True, exist_ok=True)
    handle = open(root / "run.lock", "a+b")
    try:
        try:
            if os.name == "nt":
                import msvcrt
                handle.seek(0)
                msvcrt.locking(handle.fileno(), msvcrt.LK_NBLCK, 1)
            else:
                import fcntl
                fcntl.flock(handle, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except OSError as error:
            raise AlreadyRunning(str(root)) from error
        yield
    finally:
        handle.close()  # closing releases the lock on both platforms


class Bronze:
    def __init__(self, root: Path):
        self.root = root
        self.files_dir = root / "bronze"
        self.files_dir.mkdir(parents=True, exist_ok=True)
        self.db = sqlite3.connect(root / "state.sqlite", isolation_level=None)
        self.db.row_factory = sqlite3.Row
        self.db.execute("PRAGMA journal_mode=WAL")
        self.db.executescript(SCHEMA)

    def close(self):
        self.db.close()

    @contextmanager
    def tx(self):
        self.db.execute("BEGIN IMMEDIATE")
        try:
            yield
        except BaseException:
            self.db.execute("ROLLBACK")
            raise
        self.db.execute("COMMIT")

    # cursor ---------------------------------------------------------------------------------
    def cursor(self, name: str) -> int:
        row = self.db.execute("SELECT value FROM cursor WHERE name=?", (name,)).fetchone()
        return row["value"] if row else 0

    def cursors(self) -> dict[str, int]:
        return {r["name"]: r["value"] for r in self.db.execute("SELECT * FROM cursor ORDER BY name")}

    def advance_cursor(self, name: str, value: int) -> None:
        self.db.execute("INSERT INTO cursor VALUES (?, ?) ON CONFLICT(name) DO UPDATE SET value=max(value, excluded.value)",
                        (name, value))

    # messages -------------------------------------------------------------------------------
    def has_message(self, message_key: str) -> bool:
        return self.db.execute("SELECT 1 FROM messages WHERE message_key=?", (message_key,)).fetchone() is not None

    def path_of(self, sha: str) -> Path:
        return self.files_dir / sha[:2] / sha

    def ingest(self, message, check, binding_id: str | None = None) -> list[dict]:
        """Records one message and its attachments in one SQLite transaction. `check(filename, mime, size)` returns
        a quarantine reason or None. Returns one outcome per attachment: new / duplicate_file / quarantined."""
        outcomes = []
        with self.tx():
            if self.has_message(message.message_key):
                return []
            self.db.execute("INSERT INTO messages VALUES (?,?,?,?,?,?)", (
                message.message_key, sha256_hex(message.message_id_header), message.sender,
                message.internal_date_ms, len(message.attachments), now_iso()))
            for index, att in enumerate(message.attachments):
                sha = sha256_hex(att.content)
                reason = check(att.filename, att.mime_type, len(att.content))
                known = self.db.execute("SELECT stored FROM blobs WHERE sha256=?", (sha,)).fetchone()
                keep = reason is None or not reason.startswith("too large")
                if known is None:
                    if keep:
                        self._store(sha, att.content)
                    self.db.execute("INSERT INTO blobs VALUES (?,?,?)", (sha, len(att.content), int(keep)))
                elif keep and not known["stored"]:
                    self._store(sha, att.content)  # a later copy within the limit brings the bytes
                    self.db.execute("UPDATE blobs SET stored=1 WHERE sha256=?", (sha,))
                outcome = "quarantined" if reason else "duplicate_file" if known is not None else "new"
                self.db.execute("INSERT INTO deliveries VALUES (?,?,?,?,?,?,?,?,?,?,?)", (
                    message.message_key, index, att.filename, att.mime_type, len(att.content), sha, message.sender,
                    binding_id, "quarantined" if reason else "pending", reason, now_iso()))
                outcomes.append({"sha256": sha, "filename": att.filename, "outcome": outcome, "reason": reason})
        return outcomes

    def _store(self, sha: str, content: bytes) -> None:
        """Write-once: the final name appears only after the bytes are complete (rename is atomic)."""
        path = self.path_of(sha)
        if path.exists():
            return
        path.parent.mkdir(parents=True, exist_ok=True)
        temp = path.with_suffix(".part")
        temp.write_bytes(content)
        os.replace(temp, path)

    # deliveries -----------------------------------------------------------------------------
    def deliveries(self, status: str) -> list[sqlite3.Row]:
        return self.db.execute(
            "SELECT d.*, b.stored FROM deliveries d JOIN blobs b USING (sha256) WHERE d.status=?"
            " ORDER BY d.message_key, d.part_index", (status,)).fetchall()

    def set_delivery(self, row, **fields) -> None:
        fields["updated_at"] = now_iso()
        names = ", ".join(f"{k}=?" for k in fields)
        self.db.execute(f"UPDATE deliveries SET {names} WHERE message_key=? AND part_index=?",
                        (*fields.values(), row["message_key"], row["part_index"]))

    def route(self, delivery, binding_id: str) -> None:
        """The delivery joins the job of its bytes and binding; an existing job (pending, gold, quarantined) stays."""
        with self.tx():
            self.db.execute(
                "INSERT INTO jobs (sha256,binding_id,first_message_key,filename,status,updated_at) VALUES (?,?,?,?,?,?)"
                " ON CONFLICT DO NOTHING",
                (delivery["sha256"], binding_id, delivery["message_key"], delivery["filename"], "pending", now_iso()))
            self.set_delivery(delivery, status="routed", reason=None, binding_id=binding_id)

    # jobs -----------------------------------------------------------------------------------
    def jobs(self, status: str | None = None) -> list[sqlite3.Row]:
        where, args = ("WHERE j.status=?", (status,)) if status else ("", ())
        return self.db.execute(
            f"SELECT j.*, b.size, b.stored FROM jobs j JOIN blobs b USING (sha256) {where}"
            " ORDER BY j.updated_at, j.sha256, j.binding_id", args).fetchall()

    def set_job(self, sha: str, binding_id: str, **fields) -> None:
        fields["updated_at"] = now_iso()
        names = ", ".join(f"{k}=?" for k in fields)
        self.db.execute(f"UPDATE jobs SET {names} WHERE sha256=? AND binding_id=?", (*fields.values(), sha, binding_id))

    def items(self) -> list[dict]:
        """What the operator sees: every job, plus every delivery that is quarantined before reaching a job."""
        out = [{"kind": "job", **dict(r)} for r in self.jobs()]
        out += [{"kind": "delivery", **dict(r)} for r in self.deliveries("quarantined")]
        return out

    def message(self, message_key: str) -> sqlite3.Row:
        return self.db.execute("SELECT * FROM messages WHERE message_key=?", (message_key,)).fetchone()

    def read(self, sha: str) -> bytes:
        data = self.path_of(sha).read_bytes()
        if sha256_hex(data) != sha:
            raise RuntimeError(f"bronze file {sha} changed on disk")
        return data
