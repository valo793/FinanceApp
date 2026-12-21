"""Silver and Gold on PySpark `local[N]`.

Silver: Spark reads the Bronze bytes (`binaryFile`), parses each file with the adapter's pure function and types
the rows; a file with any bad row produces no rows and is quarantined. Parquet is written with pyarrow from
`DataFrame.toArrow()` (D-13: Spark's own writer needs Hadoop winutils on Windows).
Gold: Spark computes fingerprint, occurrence, dedupe_key and entry_id; classification, refund links and the
batch envelope are pure Python (`canonical`), and the batch is checked against the v1 schema before it is written.
"""

from __future__ import annotations

import json
import os
import sys
from pathlib import Path

import jsonschema
import pyarrow as pa
import pyarrow.parquet as pq

from . import canonical, nubank
from .canonical import Quarantine

REPO = Path(__file__).resolve().parents[4]
BATCH_SCHEMA = REPO / "docs" / "finance-sync" / "contracts" / "import-batch.v1.schema.json"
ADAPTERS = {nubank.ADAPTER: nubank}

ROW_FIELDS = "row_number INT, row_sha256 STRING, posted_date STRING, amount_minor LONG, external_id STRING, " \
             "description_raw STRING, description_normalized STRING"
PARSED = f"error STRING, rows ARRAY<STRUCT<{ROW_FIELDS}>>"
SILVER_SCHEMA = pa.schema([
    ("file_sha256", pa.string()), ("binding_id", pa.string()), ("account_id", pa.string()),
    ("row_number", pa.int32()), ("row_sha256", pa.string()), ("posted_date", pa.date32()),
    ("amount_minor", pa.int64()), ("external_id", pa.string()), ("description_raw", pa.string()),
    ("description_normalized", pa.string()),
])


def spark_session(cfg: dict, root: Path):
    """Started only when there is work and stopped right after (no idle Spark). UI off, temp under the state root."""
    os.environ.setdefault("PYSPARK_PYTHON", sys.executable)
    os.environ.setdefault("PYSPARK_DRIVER_PYTHON", sys.executable)
    from pyspark.sql import SparkSession
    spark_cfg = cfg.get("spark", {})
    temp = root / "spark-tmp"
    temp.mkdir(parents=True, exist_ok=True)
    return (SparkSession.builder.master(spark_cfg.get("master", "local[2]")).appName("finance-sync")
            .config("spark.ui.enabled", "false")
            .config("spark.driver.memory", spark_cfg.get("driver_memory", "1g"))
            .config("spark.local.dir", str(temp))
            .config("spark.sql.shuffle.partitions", str(spark_cfg.get("shuffle_partitions", 2)))
            .config("spark.sql.session.timeZone", "UTC")
            .getOrCreate())


def _parse_udf(adapter_name: str):
    from pyspark.sql.functions import udf
    adapter = ADAPTERS[adapter_name]

    @udf(returnType=PARSED)
    def parse(content):
        try:
            return {"error": None, "rows": adapter.parse(bytes(content))}
        except Quarantine as reason:
            return {"error": str(reason), "rows": None}
    return parse


def silver(spark, jobs: list[dict], silver_dir: Path) -> dict[str, str | None]:
    """jobs: {sha256, path, binding}. Returns sha256 -> quarantine reason (None when Silver was written)."""
    from pyspark.sql import functions as F
    if not jobs:
        return {}
    by_sha = {j["sha256"]: j for j in jobs}
    meta = spark.createDataFrame(
        [(j["sha256"], j["binding"]["binding_id"], j["binding"]["account_id"], j["binding"]["adapter"]) for j in jobs],
        "file_sha256 STRING, binding_id STRING, account_id STRING, adapter STRING")
    raw = (spark.read.format("binaryFile").load([str(j["path"]) for j in jobs])
           .select(F.sha2("content", 256).alias("file_sha256"), "content"))
    joined = raw.join(meta, "file_sha256")
    outcome: dict[str, str | None] = {}
    frames = []
    for adapter_name in sorted({j["binding"]["adapter"] for j in jobs}):
        parsed = joined.filter(F.col("adapter") == adapter_name).withColumn("parsed", _parse_udf(adapter_name)("content"))
        parsed = parsed.select("file_sha256", "binding_id", "account_id", "parsed.*").cache()
        for row in parsed.filter(F.col("error").isNotNull()).select("file_sha256", "error").collect():
            outcome[row.file_sha256] = row.error
        frames.append(parsed.filter(F.col("error").isNull())
                      .select("file_sha256", "binding_id", "account_id", F.explode("rows").alias("r"))
                      .select("file_sha256", "binding_id", "account_id", "r.row_number", "r.row_sha256",
                              F.to_date("r.posted_date").alias("posted_date"), "r.amount_minor", "r.external_id",
                              "r.description_raw", "r.description_normalized"))
    table = frames[0]
    for frame in frames[1:]:
        table = table.unionByName(frame)
    arrow = table.toArrow().cast(SILVER_SCHEMA)
    for sha in by_sha:
        if sha in outcome:
            continue
        rows = arrow.filter(pa.compute.equal(arrow["file_sha256"], sha)).sort_by("row_number")
        target = silver_dir / f"file_sha256={sha}"
        target.mkdir(parents=True, exist_ok=True)
        temp = target / "part-0.parquet.tmp"
        pq.write_table(rows, temp)
        os.replace(temp, target / "part-0.parquet")
        outcome[sha] = None if rows.num_rows else "no rows"
    return outcome


def gold_rows(spark, silver_dir: Path, shas: list[str]) -> dict[str, list[dict]]:
    """Identity columns per Silver row, in file order: sha256 -> rows."""
    from pyspark.sql import Window, functions as F
    if not shas:
        return {}
    df = spark.read.parquet(*[str(silver_dir / f"file_sha256={s}" / "part-0.parquet") for s in shas])
    fp = F.sha2(F.concat_ws("|", F.lit("v1"), "account_id", F.date_format("posted_date", "yyyy-MM-dd"),
                            F.col("amount_minor").cast("string"), F.lit(canonical.CURRENCY), "description_normalized"), 256)
    occurrence = F.row_number().over(Window.partitionBy("file_sha256", "fingerprint").orderBy("row_number"))
    key = F.when(F.col("external_id").isNotNull(), F.concat(F.lit("ext:"), "external_id")) \
        .otherwise(F.concat(F.lit("fp:"), "fingerprint", F.lit(":"), F.col("occurrence").cast("string")))
    entry = F.concat(F.lit("ent_"), F.substring(F.sha2(F.concat_ws("|", F.lit("v1"), "account_id", "dedupe_key"), 256), 1, 32))
    rows = (df.withColumn("fingerprint", fp).withColumn("occurrence", occurrence).withColumn("dedupe_key", key)
            .withColumn("entry_id", entry).withColumn("posted_date", F.date_format("posted_date", "yyyy-MM-dd"))
            .orderBy("file_sha256", "row_number").collect())
    out: dict[str, list[dict]] = {s: [] for s in shas}
    for row in rows:
        out[row.file_sha256].append(row.asDict())
    return out


def build_batch(rows: list[dict], binding: dict, rules: dict, file_sha: str, generated_at: str,
                message_ref: str | None, received_at: str | None) -> dict:
    adapter = ADAPTERS[binding["adapter"]]
    account_id = binding["account_id"]
    entries = []
    for r in rows:
        kind, counterparty, classification = canonical.classify(
            r["description_normalized"], r["amount_minor"], account_id,
            {"own_counterparties": rules["own_counterparties"], "institution": adapter.RULES})
        entries.append({
            "entry_id": r["entry_id"], "dedupe_key": r["dedupe_key"], "external_id": r["external_id"],
            "fingerprint": r["fingerprint"], "occurrence": r["occurrence"], "posted_date": r["posted_date"],
            "value_date": None, "amount_minor": r["amount_minor"], "kind": kind,
            "description_raw": r["description_raw"], "description_normalized": r["description_normalized"],
            "counterparty_account_id": counterparty, "reverses_entry_id": None, "classification": classification,
            "provenance": {"file_sha256": file_sha, "row_number": r["row_number"], "row_sha256": r["row_sha256"]},
        })
    keys = [e["dedupe_key"] for e in entries]
    if len(set(keys)) != len(keys):
        raise Quarantine("the same bank id appears twice in one file")
    canonical.link_refunds(entries)
    dates = sorted(e["posted_date"] for e in entries)
    batch = canonical.finalize({
        "schema_version": 1, "format": "financeapp.import-batch",
        "idempotency_key": canonical.idempotency_key(file_sha, adapter.ADAPTER, adapter.ADAPTER_VERSION, account_id),
        "generated_at": generated_at, "owner_user_id": binding["owner_user_id"], "account_id": account_id,
        "account_type": binding["account_type"], "currency": canonical.CURRENCY, "minor_unit_exponent": 2,
        "timezone": "America/Sao_Paulo",
        "source": {"institution": adapter.INSTITUTION, "adapter": adapter.ADAPTER, "adapter_version": adapter.ADAPTER_VERSION,
                   "file_sha256": file_sha, "binding_id": binding["binding_id"], "message_ref": message_ref,
                   "received_at": received_at},
        "statement": {"period_start": dates[0], "period_end": dates[-1], "period_source": "inferred_from_rows",
                      "opening_balance_minor": None, "closing_balance_minor": None},
        "entries": entries,
        "quality": {"rows_read": len(rows), "rows_accepted": len(entries), "rows_rejected": 0},
    })
    problems = [e.message for e in _validator().iter_errors(batch)]
    if problems:
        raise Quarantine(f"gold batch fails schema: {problems[0]}")
    return batch


_VALIDATOR = None


def _validator():
    global _VALIDATOR
    if _VALIDATOR is None:
        _VALIDATOR = jsonschema.Draft202012Validator(json.loads(BATCH_SCHEMA.read_text(encoding="utf-8")),
                                                     format_checker=jsonschema.FormatChecker())
    return _VALIDATOR
