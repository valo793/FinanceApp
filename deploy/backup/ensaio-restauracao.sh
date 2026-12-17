#!/usr/bin/env bash
# Restores a backup into a scratch database and compares every table's row count with the live one.
# The live database is only read. The scratch database is dropped at the end, also on failure.
#   ensaio-restauracao.sh [arquivo.dump]   (default: the newest file in BACKUP_DIR)
set -euo pipefail

CONTAINER="${CONTAINER:-financeapp-postgres-1}"
DB_USER="${DB_USER:-financeapp}"
DB_NAME="${DB_NAME:-financeapp}"
BACKUP_DIR="${BACKUP_DIR:-/srv/backups/financeapp/daily}"
PG_EXEC="${PG_EXEC-docker exec -i -u postgres $CONTAINER}"
SCRATCH="${DB_NAME}_restore_check"

dump="${1:-$(ls -1 "$BACKUP_DIR"/financeapp-*.dump | sort | tail -n 1)}"
[[ -s "$dump" ]] || { echo "nenhum backup em $BACKUP_DIR" >&2; exit 1; }

psql_on() { $PG_EXEC psql -X -q -A -t -v ON_ERROR_STOP=1 -U "$DB_USER" -d "$1" "${@:2}" | tr -d '\r'; }
counts() {
  psql_on "$1" -c "select table_name || ' ' || (xpath('/row/c/text()', query_to_xml(format('select count(*) as c from %I.%I', table_schema, table_name), false, true, '')))[1]::text
                   from information_schema.tables where table_schema = 'public' and table_type = 'BASE TABLE' order by 1"
}

psql_on postgres -c "drop database if exists \"$SCRATCH\""
trap 'psql_on postgres -c "drop database if exists \"$SCRATCH\"" || true' EXIT
psql_on postgres -c "create database \"$SCRATCH\""
$PG_EXEC pg_restore -U "$DB_USER" -d "$SCRATCH" --no-owner --exit-on-error < "$dump"

restored="$(counts "$SCRATCH")"
live="$(counts "$DB_NAME")"
echo "$restored" | awk '{ printf "  %-32s %s\n", $1, $2 }'
if [[ "$restored" != "$live" ]]; then
  echo "AVISO: a base atual mudou desde o backup ou a restauração está incompleta:" >&2
  diff <(echo "$live") <(echo "$restored") >&2 || true
fi
echo "restauração ok: $dump ($(echo "$restored" | wc -l | tr -d ' ') tabelas)"
