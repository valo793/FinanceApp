# Finance Sync ingestion pipeline (FS-01)

E-mail attachment → **Bronze** (immutable bytes by sha256 + SQLite manifest) → **Silver** (PySpark `local[N]`, Parquet) → **Gold** (canonical import batch v1 + quality report). Synthetic data only in this repository.

```powershell
cd tools/finance-sync/pipeline
python -m venv .venv; .venv\Scripts\python -m pip install -r requirements.txt
$env:PYTHONPATH = (Get-Location).Path   # Spark workers import finsync from here
.venv\Scripts\python -m pip install -r requirements-test.txt
.venv\Scripts\python -m pytest -q
.venv\Scripts\python -m finsync --config <config.json> run --eml-dir <folder of .eml>
.venv\Scripts\python -m finsync --config <config.json> drop <file.csv> <binding_id>
.venv\Scripts\python -m finsync --config <config.json> reprocess [--sha <sha256>]
.venv\Scripts\python -m finsync --config <config.json> status
```

Needs Java 17+ for Spark. The real config (bindings, routes, state folder) lives outside Git.

| Piece | File | Rule |
|---|---|---|
| Mailbox | `finsync/mail.py` | `MailSource` interface; `GmailMailSource` over an authorised service object (OAuth is FS-05), `FakeMailSource` in tests, `EmlDirMailSource` for rehearsals (receive time from the top `Received` header, never `Date`). Auth errors stop the run; transient errors back off. One cursor per source, never past the clock. |
| Bronze | `finsync/bronze.py` | Bytes kept once per sha256 (renamed resend = `duplicate_file`); one delivery row per attachment, checked and routed on its own (a rejected copy never hides a valid one); one job per (sha256, binding). Recovery window (default 72 h); a run lock refuses overlapping runs. Nothing deletes or marks e-mails. |
| Routing | `finsync/pipeline.py` | Size, extension and MIME are checked again before routing (reprocessing included). A delivery goes to exactly one configured binding (sender + file-name pattern); none or two → quarantine. Sender routes, it never authenticates. |
| Silver | `finsync/layers.py`, `finsync/nubank.py` | Spark reads the bytes (`binaryFile`), the adapter parses all rows or none (an unreadable line or an adapter error quarantines that job only); Parquet per job via pyarrow (D-13). |
| Gold | `finsync/layers.py`, `finsync/canonical.py` | Fingerprint/occurrence/dedupe key/entry id in Spark; classification, refund links and status in pure Python; schema-checked; written once per idempotency key. |

Config keys: `root`, `bindings` + `own_counterparties` (or `bindings_file`, same format as `fixtures/nubank/bindings.json`), `routes` (`binding_id`, `senders`, `filename_pattern`), optional `limits` (`max_bytes`, `extensions`, `mime_types`), `mail` (`recovery_window_hours`, `attempts`, `backoff_seconds`), `spark` (`master`, `driver_memory`, `shuffle_partitions`).
