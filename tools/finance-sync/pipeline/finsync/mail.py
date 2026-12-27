"""Mailbox access behind one interface. The pipeline only sees `MailSource`; tests use `FakeMailSource`.

`GmailMailSource` maps the Gmail API (users.messages list/get, attachments get) onto it. It takes an already
authorised service object; obtaining one (OAuth, gmail.readonly scope, token refresh and revocation) is FS-05
wiring and is not done here.
"""

from __future__ import annotations

import base64
import hashlib
from dataclasses import dataclass, field
from email.utils import parseaddr
from typing import Iterable, Protocol


class MailAuthError(Exception):
    """Credentials are missing, expired or revoked: retrying will not help, a person must re-authorise."""


class MailUnavailable(Exception):
    """Transient failure (network, 5xx, rate limit): retried with backoff."""


@dataclass(frozen=True)
class Attachment:
    filename: str
    mime_type: str
    content: bytes


@dataclass(frozen=True)
class Message:
    message_key: str          # provider id, stable for the mailbox
    message_id_header: str    # RFC 5322 Message-ID (only its hash is kept)
    sender: str               # bare address from From; used for routing, never as proof of origin
    internal_date_ms: int     # receive time set by the mail server (never the sender's Date), epoch milliseconds
    attachments: tuple[Attachment, ...] = field(default_factory=tuple)


class MailSource(Protocol):
    cursor_name: str
    """Identifies provider + mailbox (+ selection): each source keeps its own cursor."""

    def list_since(self, since_ms: int) -> Iterable[str]:
        """Provider ids of messages received at or after since_ms, any order."""

    def fetch(self, message_key: str) -> Message: ...


class FakeMailSource:
    """In-memory mailbox for tests; `fail_next` raises the given errors on the next calls."""

    def __init__(self, messages: Iterable[Message] = ()):
        self.messages = {m.message_key: m for m in messages}
        self.cursor_name = "fake"
        self.fail_next: list[Exception] = []
        self.calls = 0

    def add(self, message: Message) -> None:
        self.messages[message.message_key] = message

    def _maybe_fail(self):
        self.calls += 1
        if self.fail_next:
            raise self.fail_next.pop(0)

    def list_since(self, since_ms: int) -> list[str]:
        self._maybe_fail()
        return [k for k, m in self.messages.items() if m.internal_date_ms >= since_ms]

    def fetch(self, message_key: str) -> Message:
        self._maybe_fail()
        return self.messages[message_key]


class GmailMailSource:
    """Gmail API adapter over an authorised `googleapiclient` service (or any object with the same shape)."""

    def __init__(self, service, query: str = "has:attachment", user_id: str = "me"):
        self.service, self.query, self.user_id = service, query, user_id
        self.cursor_name = f"gmail:{hashlib.sha256(f'{user_id}|{query}'.encode()).hexdigest()[:16]}"

    def _call(self, request):
        try:
            return request.execute()
        except Exception as error:  # googleapiclient.errors.HttpError carries resp.status
            status = getattr(getattr(error, "resp", None), "status", None)
            if status in (401, 403):
                raise MailAuthError(f"gmail refused credentials ({status})") from error
            raise MailUnavailable(f"gmail unavailable ({status or type(error).__name__})") from error

    def list_since(self, since_ms: int) -> list[str]:
        messages = self.service.users().messages()
        # Gmail matches nothing for "after:0", so a fresh cursor lists by the configured query alone.
        since_s = since_ms // 1000
        query, ids, token = (f"{self.query} after:{since_s}" if since_s > 0 else self.query), [], None
        while True:
            page = self._call(messages.list(userId=self.user_id, q=query, pageToken=token))
            ids += [m["id"] for m in page.get("messages", [])]
            token = page.get("nextPageToken")
            if not token:
                return ids

    def fetch(self, message_key: str) -> Message:
        messages = self.service.users().messages()
        raw = self._call(messages.get(userId=self.user_id, id=message_key, format="full"))
        headers = {h["name"].lower(): h["value"] for h in raw["payload"].get("headers", [])}
        attachments = []
        for part in _walk(raw["payload"]):
            body = part.get("body", {})
            if not part.get("filename"):
                continue
            if "attachmentId" in body:  # small attachments come inline in body.data instead
                body = self._call(messages.attachments().get(userId=self.user_id, messageId=message_key, id=body["attachmentId"]))
            elif "data" not in body:
                continue
            attachments.append(Attachment(part["filename"], part.get("mimeType", ""), _b64url(body["data"])))
        return Message(message_key, headers.get("message-id", message_key), parseaddr(headers.get("from", ""))[1].lower(),
                       int(raw["internalDate"]), tuple(attachments))


def _walk(part):
    yield part
    for child in part.get("parts", []) or []:
        yield from _walk(child)


def _b64url(text: str) -> bytes:
    return base64.urlsafe_b64decode(text + "=" * (-len(text) % 4))


class EmlDirMailSource:
    """Messages saved as .eml files in a folder (manual runs and rehearsals). The key is the sha256 of the file."""

    def __init__(self, folder):
        from pathlib import Path
        self.folder = Path(folder)
        self.cursor_name = f"eml:{hashlib.sha256(str(self.folder.resolve()).encode()).hexdigest()[:16]}"

    def _load(self):
        from email import policy
        from email.parser import BytesParser
        from email.utils import parsedate_to_datetime
        out = {}
        for path in sorted(self.folder.glob("*.eml")):
            raw = path.read_bytes()
            msg = BytesParser(policy=policy.default).parsebytes(raw)
            key = "eml:" + hashlib.sha256(raw).hexdigest()
            at = _received_ms(msg, parsedate_to_datetime) or int(path.stat().st_mtime * 1000)
            attachments = tuple(Attachment(part.get_filename() or "", part.get_content_type(), part.get_payload(decode=True) or b"")
                                for part in msg.iter_attachments())
            out[key] = Message(key, msg["Message-ID"] or key, parseaddr(msg["From"] or "")[1].lower(), at, attachments)
        return out

    def list_since(self, since_ms: int) -> list[str]:
        return [k for k, m in self._load().items() if m.internal_date_ms >= since_ms]

    def fetch(self, message_key: str) -> Message:
        return self._load()[message_key]


def _received_ms(msg, parsedate) -> int | None:
    """Time stamped by the receiving server: the date after ';' of the topmost Received header. The Date header is
    written by the sender and is never used."""
    received = msg.get_all("Received") or []
    if not received:
        return None
    try:
        return int(parsedate(str(received[0]).rsplit(";", 1)[1].strip()).timestamp() * 1000)
    except (IndexError, TypeError, ValueError):
        return None
