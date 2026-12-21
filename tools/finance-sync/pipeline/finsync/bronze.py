"""Bronze: immutable attachment bytes addressed by sha256 plus a SQLite manifest (messages, attachments, files, cursor).

The manifest is the pipeline's durable state: a message is ingested once, a file once per sha256, whatever its
name or how many e-mails carry it. Nothing here deletes or marks e-mails.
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
CREATE TABLE IF NOT EXISTS attachments (
    message_key TEXT NOT NULL REFERENCES messages(message_key), part_index INTEGER NOT NULL,
    filename TEXT NOT NULL, mime_type TEXT NOT NULL, size INTEGER NOT NULL, sha256 TEXT NOT NULL,
    outcome TEXT NOT NULL CHECK (outcome IN ('new', 'duplicate_file', 'quarantined')), reason TEXT,
    PRIMARY KEY (message_key, part_index));
CREATE TABLE IF NOT EXISTS files (
    sha256 TEXT PRIMARY KEY, size INTEGER NOT NULL, stored INTEGER NOT NULL,
    first_message_key TEXT NOT NULL, filename TEXT NOT NULL, sender TEXT NOT NULL,
    status TEXT NOT NULL CHECK (status IN ('pending', 'gold', 'quarantined')),
    reason TEXT, binding_id TEXT, adapter_version TEXT, idempotency_key TEXT,
    import_status TEXT, updated_at TEXT NOT NULL);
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
    def cursor(self) -> int:
        row = self.db.execute("SELECT value FROM cursor WHERE name='mail'").fetchone()
        return row["value"] if row else 0

    def advance_cursor(self, value: int) -> None:
        self.db.execute("INSERT INTO cursor VALUES ('mail', ?) ON CONFLICT(name) DO UPDATE SET value=max(value, excluded.value)", (value,))

    # messages -------------------------------------------------------------------------------
    def has_message(self, message_key: str) -> bool:
        return self.db.execute("SELECT 1 FROM messages WHERE message_key=?", (message_key,)).fetchone() is not None

    def path_of(self, sha: str) -> Path:
        return self.files_dir / sha[:2] / sha

    def ingest(self, message, check) -> list[dict]:
        """Records one message and its attachments in one SQLite transaction. `check(attachment)` returns a
        quarantine reason or None. Returns one outcome per attachment."""
        outcomes = []
        with self.tx():
            if self.has_message(message.message_key):
                return []
            self.db.execute("INSERT INTO messages VALUES (?,?,?,?,?,?)", (
                message.message_key, sha256_hex(message.message_id_header), message.sender,
                message.internal_date_ms, len(message.attachments), now_iso()))
            for index, att in enumerate(message.attachments):
                sha = sha256_hex(att.content)
                reason = check(att)
                known = self.db.execute("SELECT status FROM files WHERE sha256=?", (sha,)).fetchone()
                if known is not None:
                    outcome = "duplicate_file"
                elif reason is not None:
                    outcome = "quarantined"
                else:
                    outcome = "new"
                if known is None:
                    stored = reason is None or not reason.startswith("too large")
                    if stored:
                        self._store(sha, att.content)
                    self.db.execute(
                        "INSERT INTO files (sha256,size,stored,first_message_key,filename,sender,status,reason,updated_at)"
                        " VALUES (?,?,?,?,?,?,?,?,?)",
                        (sha, len(att.content), int(stored), message.message_key, att.filename, message.sender,
                         "quarantined" if reason else "pending", reason, now_iso()))
                self.db.execute("INSERT INTO attachments VALUES (?,?,?,?,?,?,?,?)", (
                    message.message_key, index, att.filename, att.mime_type, len(att.content), sha, outcome, reason))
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

    # files ----------------------------------------------------------------------------------
    def file(self, sha: str) -> sqlite3.Row | None:
        return self.db.execute("SELECT * FROM files WHERE sha256=?", (sha,)).fetchone()

    def files(self, status: str | None = None) -> list[sqlite3.Row]:
        if status is None:
            return self.db.execute("SELECT * FROM files ORDER BY updated_at, sha256").fetchall()
        return self.db.execute("SELECT * FROM files WHERE status=? ORDER BY updated_at, sha256", (status,)).fetchall()

    def message_of(self, sha: str) -> sqlite3.Row:
        return self.db.execute(
            "SELECT m.* FROM files f JOIN messages m ON m.message_key = f.first_message_key WHERE f.sha256=?", (sha,)).fetchone()

    def set_file(self, sha: str, **fields) -> None:
        fields["updated_at"] = now_iso()
        names = ", ".join(f"{k}=?" for k in fields)
        self.db.execute(f"UPDATE files SET {names} WHERE sha256=?", (*fields.values(), sha))

    def read(self, sha: str) -> bytes:
        data = self.path_of(sha).read_bytes()
        if sha256_hex(data) != sha:
            raise RuntimeError(f"bronze file {sha} changed on disk")
        return data
