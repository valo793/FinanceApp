#!/usr/bin/env bash
# Rehearses a release's schema migration on a disposable PostgreSQL, starting from the active release.
#
#   1. The previous API (--migrate) creates the schema of the active release; it registers a person.
#   2. The new API applies the pending migrations with --migrate-schema-only: no JWT key, connection from a
#      secret file. It runs again and must change nothing; with a bad connection it must fail.
#   3. The previous API still works on the migrated schema (login, registration, an authenticated read),
#      then the new API logs both people in.
#   4. --migrate and --backfill-analytics of the new API still work on an empty database.
#
# MODE=docker: OLD_APP and NEW_APP are image references; the database must be reachable on the host network.
# MODE=dll:    OLD_APP and NEW_APP are paths to FinanceApp.Api.dll of published Release builds.
# PGHOST, PGPORT, PGUSER and PGPASSWORD reach the server; databases are created and dropped here.
# Writes the applied migration ids to $OUT_DIR/migrations.txt and a report to $OUT_DIR/report.md.
set -euo pipefail

: "${MODE:?docker or dll}" "${OLD_APP:?}" "${NEW_APP:?}" "${PGHOST:?}" "${PGPORT:?}" "${PGUSER:?}"
OUT_DIR="${OUT_DIR:-$PWD/rehearsal}"
PYTHON="${PYTHON:-python3}"
PORT="${PORT:-5199}"
mkdir -p "$OUT_DIR"
OUT_DIR="$(cd "$OUT_DIR" && pwd)"
REPORT="$OUT_DIR/report.md"
: > "$REPORT"

DB="fa_rehearsal_$(date +%s)"
DB_EMPTY="${DB}_empty"
JWT_KEY="rehearsal-signing-key-$(date +%s)-0123456789abcdef"
PASSWORD='Ensaio-Migracao-2026!x'
ADMIN_DB="${PGDATABASE:-postgres}"

say() { printf '%s\n' "$*" | tee -a "$REPORT"; }
fail() { say "FALHOU: $*"; exit 1; }
sql() { psql -X -q -t -A -v ON_ERROR_STOP=1 -d "$1" -c "$2" | tr -d '\r'; }
connection() { printf 'Host=%s;Port=%s;Username=%s;Password=%s;Database=%s' "$PGHOST" "$PGPORT" "$PGUSER" "${PGPASSWORD:-}" "$1"; }

SECRET_DIR="$(mktemp -d)"
chmod 755 "$SECRET_DIR"   # the images run as a non-root user
# On Windows (Git Bash) the app needs the Windows form of the path.
SECRET_DIR_APP="$SECRET_DIR"; command -v cygpath >/dev/null && SECRET_DIR_APP="$(cygpath -m "$SECRET_DIR")"
cleanup() {
    stop_api || true
    for name in "$DB" "$DB_EMPTY"; do sql "$ADMIN_DB" "DROP DATABASE IF EXISTS $name WITH (FORCE)" >/dev/null 2>&1 || true; done
    rm -rf "$SECRET_DIR"
}
trap cleanup EXIT

# run <old|new> <NAME=value>... -- <arguments>; returns the app's exit code.
run() {
    local which="$1"; shift
    local app; [[ "$which" == old ]] && app="$OLD_APP" || app="$NEW_APP"
    local vars=()
    while [[ "$1" != "--" ]]; do vars+=("$1"); shift; done
    shift
    if [[ "$MODE" == docker ]]; then
        local flags=(--rm --network host -v "$SECRET_DIR:/run/secrets:ro")
        for v in "${vars[@]}"; do flags+=(-e "${v//@SECRETS@//run/secrets}"); done
        docker run "${flags[@]}" "$app" "$@"
    else
        local env_vars=()
        for v in "${vars[@]}"; do env_vars+=("${v//@SECRETS@/$SECRET_DIR_APP}"); done
        # From its own folder, as in the image (WORKDIR /app), so that appsettings.json is found.
        (cd "$(dirname "$app")" && env "${env_vars[@]}" dotnet "$app" "$@")
    fi
}

API_PID=""
API_CONTAINER=""
start_api() {
    local which="$1" db="$2" app; [[ "$which" == old ]] && app="$OLD_APP" || app="$NEW_APP"
    local vars=(ASPNETCORE_URLS="http://127.0.0.1:$PORT" "ConnectionStrings__DefaultConnection=$(connection "$db")" "Jwt__SigningKey=$JWT_KEY")
    if [[ "$MODE" == docker ]]; then
        local flags=(-d --network host)
        for v in "${vars[@]}"; do flags+=(-e "$v"); done
        API_CONTAINER="$(docker run "${flags[@]}" "$app")"
    else
        (cd "$(dirname "$app")" && exec env "${vars[@]}" dotnet "$app") > "$OUT_DIR/api-$which.log" 2>&1 &
        API_PID=$!
    fi
    for _ in $(seq 1 60); do
        curl -fsS "http://127.0.0.1:$PORT/health" >/dev/null 2>&1 && return 0
        sleep 1
    done
    [[ -n "$API_CONTAINER" ]] && docker logs "$API_CONTAINER" | tail -40
    fail "a API $which não respondeu em /health"
}
stop_api() {
    if [[ -n "$API_CONTAINER" ]]; then docker rm -f "$API_CONTAINER" >/dev/null; API_CONTAINER=""; fi
    if [[ -n "$API_PID" ]]; then kill "$API_PID" 2>/dev/null || true; wait "$API_PID" 2>/dev/null || true; API_PID=""; fi
}

# post <path> <json> [token]; prints "<status> <body>".
post() {
    local auth=(); [[ -n "${3:-}" ]] && auth=(-H "Authorization: Bearer $3")
    curl -sS -o "$OUT_DIR/body.json" -w '%{http_code}' -X POST -H 'Content-Type: application/json' "${auth[@]}" \
        --data "$2" "http://127.0.0.1:$PORT$1"
}
get() { curl -sS -o "$OUT_DIR/body.json" -w '%{http_code}' -H "Authorization: Bearer $2" "http://127.0.0.1:$PORT$1"; }
token() { "$PYTHON" -c "import json,sys;print(json.load(open(sys.argv[1]))['accessToken'])" "$OUT_DIR/body.json"; }
credentials() { printf '{"email":"%s","password":"%s","deviceName":"ensaio"}' "$1" "$PASSWORD"; }

login() {
    local status; status="$(post /api/v1/auth/login "$(credentials "$1")")"
    [[ "$status" == 200 ]] || fail "login de $1 na API $2 respondeu $status: $(cat "$OUT_DIR/body.json")"
    token
}

history() { sql "$DB" 'SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY 1'; }
state() {
    # pg_dump 16.10+ writes a random \restrict key on every run.
    pg_dump --schema-only --no-owner --no-privileges -d "$DB" | grep -v '^\\\(un\)\?restrict '
    sql "$DB" 'SELECT "MigrationId", "ProductVersion" FROM "__EFMigrationsHistory" ORDER BY 1'
    sql "$DB" "SELECT md5(string_agg(t::text, '|' ORDER BY t::text)) FROM users t"
    sql "$DB" "SELECT table_name, (xpath('/row/c/text()', query_to_xml(format('SELECT count(*) AS c FROM %I', table_name), false, true, '')))[1]::text
               FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE' ORDER BY 1"
}

say "# Ensaio de migração"
say ""
say "- Modo: $MODE"
say "- API anterior: $OLD_APP"
say "- API nova: $NEW_APP"
say ""

sql "$ADMIN_DB" "CREATE DATABASE $DB" >/dev/null

# 1. Schema of the active release, and a person registered by it.
run old "ConnectionStrings__DefaultConnection=$(connection "$DB")" "Jwt__SigningKey=$JWT_KEY" -- --migrate > "$OUT_DIR/old-migrate.log" 2>&1 \
    || { tail -40 "$OUT_DIR/old-migrate.log"; fail "--migrate da API anterior"; }
BEFORE="$(history)"
say "## 1. Schema do release ativo"
say ""
say "Migrações aplicadas pela API anterior: $(echo "$BEFORE" | wc -l)"
say "Última: $(echo "$BEFORE" | tail -1)"

start_api old "$DB"
status="$(post /api/v1/auth/register "$(credentials ana@ensaio.test)")"
[[ "$status" =~ ^20[01]$ ]] || fail "cadastro na API anterior respondeu $status: $(cat "$OUT_DIR/body.json")"
login ana@ensaio.test anterior >/dev/null
stop_api
say "Pessoa cadastrada pela API anterior: ana@ensaio.test, PasswordHashVersion = $(sql "$DB" "SELECT \"PasswordHashVersion\" FROM users WHERE \"Email\" = 'ana@ensaio.test'")"
say ""

# 2. Pending migrations with --migrate-schema-only: connection from a secret file and no JWT key.
connection "$DB" > "$SECRET_DIR/db"
chmod 644 "$SECRET_DIR/db"
say "## 2. --migrate-schema-only"
say ""
run new "ConnectionStrings__DefaultConnectionFile=@SECRETS@/db" -- --migrate-schema-only > "$OUT_DIR/new-migrate-1.log" 2>&1 \
    || { tail -40 "$OUT_DIR/new-migrate-1.log"; fail "--migrate-schema-only terminou com código $?"; }
AFTER="$(history)"
echo "$AFTER" > "$OUT_DIR/migrations.txt"
NEW_IDS="$(grep -vxF -f <(echo "$BEFORE") <<< "$AFTER" || true)"
[[ -n "$NEW_IDS" ]] || fail "nenhuma migração nova no histórico do EF Core"
grep -q 'Now listening' "$OUT_DIR/new-migrate-1.log" && fail "o modo de migração abriu HTTP"
say "Código de saída: 0 (sem chave JWT, conexão por arquivo de secret, sem HTTP)"
say "Migrações novas no histórico do EF Core:"
echo "$NEW_IDS" | sed 's/^/- /' | tee -a "$REPORT"
say "PasswordHashVersion de ana@ensaio.test depois: $(sql "$DB" "SELECT \"PasswordHashVersion\" FROM users WHERE \"Email\" = 'ana@ensaio.test'")"

state > "$OUT_DIR/state-1.txt"
run new "ConnectionStrings__DefaultConnectionFile=@SECRETS@/db" -- --migrate-schema-only > "$OUT_DIR/new-migrate-2.log" 2>&1 \
    || fail "a segunda execução de --migrate-schema-only falhou"
state > "$OUT_DIR/state-2.txt"
diff -u "$OUT_DIR/state-1.txt" "$OUT_DIR/state-2.txt" > "$OUT_DIR/state.diff" || fail "a reaplicação mudou o banco (veja state.diff)"
say "Reaplicação: código 0, schema, histórico e dados idênticos"

set +e
run new "ConnectionStrings__DefaultConnection=Host=127.0.0.1;Port=1;Username=x;Password=x;Database=x;Timeout=3" -- --migrate-schema-only > "$OUT_DIR/new-migrate-fail.log" 2>&1
bad_connection=$?
run new "ConnectionStrings__DefaultConnectionFile=@SECRETS@/missing" -- --migrate-schema-only > "$OUT_DIR/new-migrate-nofile.log" 2>&1
missing_file=$?
set -e
[[ $bad_connection -ne 0 ]] || fail "com conexão inválida o código foi 0"
[[ $missing_file -ne 0 ]] || fail "com arquivo de secret ausente o código foi 0"
say "Falha: conexão inválida terminou com código $bad_connection; arquivo de secret ausente, com $missing_file"
say ""

# 3. The previous API on the migrated schema, then the new one.
say "## 3. Compatibilidade"
say ""
start_api old "$DB"
ana="$(login ana@ensaio.test anterior)"
status="$(post /api/v1/auth/register "$(credentials bia@ensaio.test)")"
[[ "$status" =~ ^20[01]$ ]] || fail "cadastro na API anterior, depois da migração, respondeu $status"
bia="$(login bia@ensaio.test anterior)"
status="$(get /api/v1/accounts "$ana")"
[[ "$status" == 200 ]] || fail "GET /api/v1/accounts na API anterior respondeu $status"
stop_api
bia_version="$(sql "$DB" "SELECT \"PasswordHashVersion\" FROM users WHERE \"Email\" = 'bia@ensaio.test'")"
say "API anterior no schema migrado: login 200, cadastro 200, leitura autenticada 200"
say "PasswordHashVersion de quem a API anterior cadastra depois da migração: $bia_version"

start_api new "$DB"
login ana@ensaio.test nova >/dev/null
login bia@ensaio.test nova >/dev/null
stop_api
say "API nova: login 200 das duas pessoas (o hash é o mesmo PBKDF2; a versão não é lida no login)"
say ""

# 4. The existing commands of the new API on an empty database.
say "## 4. --migrate e backfill analítico"
say ""
sql "$ADMIN_DB" "CREATE DATABASE $DB_EMPTY" >/dev/null
run new "ConnectionStrings__DefaultConnection=$(connection "$DB_EMPTY")" "Jwt__SigningKey=$JWT_KEY" -- --migrate > "$OUT_DIR/new-full-migrate.log" 2>&1 \
    || { tail -40 "$OUT_DIR/new-full-migrate.log"; fail "--migrate da API nova"; }
[[ "$(sql "$DB_EMPTY" 'SELECT count(*) FROM "__EFMigrationsHistory"')" == "$(echo "$AFTER" | wc -l | tr -d ' ')" ]] || fail "--migrate não aplicou todas as migrações"
run new "ConnectionStrings__DefaultConnection=$(connection "$DB_EMPTY")" "Jwt__SigningKey=$JWT_KEY" -- --backfill-analytics --dry-run > "$OUT_DIR/new-backfill.log" 2>&1 \
    || fail "--backfill-analytics --dry-run da API nova"
grep -q 'Analytics backfill:' "$OUT_DIR/new-full-migrate.log" || fail "--migrate não rodou o backfill analítico"
say "--migrate: código 0, $(echo "$AFTER" | wc -l | tr -d ' ') migrações, backfill executado; --backfill-analytics --dry-run: código 0"
say ""
say "Resultado: aprovado"
