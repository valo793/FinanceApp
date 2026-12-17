#!/usr/bin/env bash
# Daily backup of the FinanceApp database, with retention. Run it from cron on the VM (see LEIA-ME.md).
# Exits non-zero when the dump fails or looks incomplete, so cron can report it. It never touches the live data.
set -euo pipefail

CONTAINER="${CONTAINER:-financeapp-postgres-1}"
DB_USER="${DB_USER:-financeapp}"
DB_NAME="${DB_NAME:-financeapp}"
BACKUP_DIR="${BACKUP_DIR:-/srv/backups/financeapp/daily}"
KEEP_DAYS="${KEEP_DAYS:-14}"
MIN_TABLES="${MIN_TABLES:-10}"
# How pg_dump and pg_restore are reached. Empty runs the local binaries (used by the rehearsal on the devdb).
PG_EXEC="${PG_EXEC-docker exec -i -u postgres $CONTAINER}"

mkdir -p "$BACKUP_DIR"
chmod 700 "$BACKUP_DIR"
stamp="$(date -u +%Y%m%dT%H%M%SZ)"
final="$BACKUP_DIR/financeapp-$stamp.dump"
partial="$final.partial"
trap 'rm -f "$partial"' EXIT

(umask 077; $PG_EXEC pg_dump -Fc -U "$DB_USER" -d "$DB_NAME" > "$partial")
tables="$($PG_EXEC pg_restore --list < "$partial" | grep -c 'TABLE DATA' || true)"
if (( tables < MIN_TABLES )); then
  echo "backup incompleto: $tables tabelas com dados (mínimo $MIN_TABLES); o anterior foi mantido" >&2
  exit 1
fi
mv "$partial" "$final"
echo "backup ok: $final ($tables tabelas, $(du -h "$final" | cut -f1))"

# Retention: older dumps go, but the newest KEEP_DAYS days always stay, even if cron stopped for a while.
mapfile -t old < <(find "$BACKUP_DIR" -maxdepth 1 -name 'financeapp-*.dump' -mtime +"$KEEP_DAYS" | sort)
newest="$(ls -1 "$BACKUP_DIR"/financeapp-*.dump | sort | tail -n 1)"
for file in "${old[@]}"; do
  [[ "$file" == "$newest" ]] || { rm -f -- "$file"; echo "removido: $file"; }
done
