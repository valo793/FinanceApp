#!/usr/bin/env bash
# Finance Sync staging: RUNBOOK sections 1 to 4 and the backup rehearsal, run as root on the VM.
#   preparar RELEASE_JSON OWNER/REPO  -> staging folder, env, pipeline image, keys (sections 1 and 2)
#   subir    RELEASE_JSON             -> deploy key check, backup, migrations, API and Worker (section 3)
#   configurar RELEASE_JSON GMAIL_JSON -> Gmail token, staging user and accounts, pipeline.json (section 4)
#   backup   RELEASE_JSON             -> full copy as in "Backup recorrente" (section 6)
#   ensaiar  RELEASE_JSON [BACKUP]    -> restore that copy into an isolated project and check it (section 8)
# Prints only checks: no secret is written to the terminal. Production (project financeapp) is not touched.
set -Eeuo pipefail
umask 077

fail() { echo "FALHA: $*" >&2; exit 1; }
ok() { echo "OK    $*"; }
usage() { echo 'Uso: staging-setup.sh preparar RELEASE_JSON OWNER/REPO | subir RELEASE_JSON | configurar RELEASE_JSON GMAIL_NOVO_JSON | backup RELEASE_JSON | ensaiar RELEASE_JSON [BACKUP]' >&2; exit 2; }

phase=${1:-}
[[ $phase =~ ^(preparar|subir|configurar|backup|ensaiar)$ ]] || usage
meta=${2:-}
[[ $(id -u) == 0 ]] || fail 'rode com sudo'
[[ -f $meta ]] || usage

field() { sed -n "s/.*\"$1\": *\"\([^\"]*\)\".*/\1/p" "$meta" | head -n 1; }
SHA=$(field commit)
API=$(field api)
WORKER=$(field worker)
[[ $SHA =~ ^[0-9a-f]{40}$ ]] || fail 'commit inválido no release.json'
[[ $API =~ ^ghcr\.io/[a-z0-9-]+/financeapp-api@sha256:[0-9a-f]{64}$ ]] || fail 'imagem da API inválida no release.json'
[[ $WORKER =~ ^ghcr\.io/[a-z0-9-]+/financeapp-worker@sha256:[0-9a-f]{64}$ ]] || fail 'imagem do Worker inválida no release.json'

APP=/srv/apps/financeapp
SHARED=$APP/shared
REL=$APP/releases/$SHA
FS=$SHARED/finance-sync-staging
ENV=$FS/deploy.env
S=$FS/secrets
PROD_ENV=$SHARED/deploy.env
APP_UID=1654
PIPELINE=finance-sync-pipeline:$SHA
GITHUB_ED25519=SHA256:+DiY3wvvV6TuJJhbpZisF/zLDA0zPMSvHdkr4UvCOqU

[[ $(git -c safe.directory="$REL" -C "$REL" rev-parse HEAD 2>/dev/null) == "$SHA" ]] \
    || fail "o checkout $REL não está no commit do release"
ok "checkout do release ${SHA:0:7}"

dc() {
    docker compose -p financeapp-sync-staging --env-file "$ENV" \
        -f "$REL/deploy/docker-compose.yml" -f "$FS/release.override.yml" \
        -f "$REL/deploy/finance-sync/finance-sync.override.yml" "$@"
}

prod_value() { sed -n "s/^$1=//p" "$PROD_ENV" | tail -n 1 | sed -e "s/^[\"']//" -e "s/[\"']$//"; }

copy_owner() { chown --reference="$1" "$2"; chmod --reference="$1" "$2"; }

prepare() {
    local repo=${1:-}
    [[ $repo =~ ^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$ ]] || usage
    [[ ! -e $FS ]] || fail "$FS já existe: confira o que ficou de uma execução anterior antes de repetir"
    [[ -f $PROD_ENV ]] || fail "não achei $PROD_ENV"

    # Section 1: folders, previous release, image UIDs.
    local previous
    previous=$(readlink -e "$APP/current") || fail 'não achei o release atual (current)'
    install -d -m 0700 "$FS" "$S" "$FS/base"
    printf '%s\n' "$previous" > "$FS/current.anterior"
    install -d -m 0700 -o "$APP_UID" -g "$APP_UID" "$FS/publisher"
    install -d -m 0700 -o 10001 -g 10001 "$FS/pipeline"
    # The Worker mounts pipeline/gold: create it first, or Docker makes it as root and the pipeline
    # cannot write. Read access for the Worker follows IMPORTACAO-AUTOMATICA.md.
    command -v setfacl >/dev/null || fail 'setfacl ausente na VM (pacote acl)'
    install -d -m 0700 -o 10001 -g 10001 "$FS/pipeline/gold"
    setfacl -m "u:$APP_UID:r-x,o::---" "$FS/pipeline/gold"
    setfacl -m "d:u::rwx,d:u:$APP_UID:r--,d:g::---,d:m::r--,d:o::---" "$FS/pipeline/gold"
    docker pull -q "$API" >/dev/null
    docker pull -q "$WORKER" >/dev/null
    [[ $(docker run --rm --entrypoint id "$WORKER" -u) == "$APP_UID" ]] || fail "o Worker não roda com UID $APP_UID"
    ok "imagens do release baixadas; Worker com UID $APP_UID"

    # Staging-only database and JWT secrets, owned like production's.
    local name prod_file pw
    for name in DB_CONNECTION_SECRET_FILE JWT_SIGNING_KEY_SECRET_FILE POSTGRES_PASSWORD_SECRET_FILE; do
        prod_file=$(prod_value "$name")
        [[ -f $prod_file ]] || fail "não achei o arquivo de $name de produção"
    done
    pw=$(openssl rand -hex 24)
    printf '%s' "$pw" > "$FS/base/postgres_password"
    sed -E "s/(^|;)[[:space:]]*(Password|password|PWD|Pwd|pwd)[[:space:]]*=[^;]*/\1Password=$pw/" \
        "$(prod_value DB_CONNECTION_SECRET_FILE)" > "$FS/base/db_connection"
    grep -q "Password=$pw" "$FS/base/db_connection" || fail 'não consegui trocar a senha na conexão de staging'
    openssl rand -base64 48 | tr -d '\n' > "$FS/base/jwt_signing_key"
    copy_owner "$(prod_value DB_CONNECTION_SECRET_FILE)" "$FS/base/db_connection"
    copy_owner "$(prod_value JWT_SIGNING_KEY_SECRET_FILE)" "$FS/base/jwt_signing_key"
    copy_owner "$(prod_value POSTGRES_PASSWORD_SECRET_FILE)" "$FS/base/postgres_password"
    unset pw
    ok 'senha do banco, conexão e chave JWT exclusivas de staging'

    grep -Ev '^(DB_CONNECTION_SECRET_FILE|JWT_SIGNING_KEY_SECRET_FILE|POSTGRES_PASSWORD_SECRET_FILE|FINANCEAPP_IMAGE_TAG|COMPOSE_[A-Z_]*|FINANCE_SYNC_[A-Z_]*)=' \
        "$PROD_ENV" > "$ENV"
    cat >> "$ENV" <<EOF
DB_CONNECTION_SECRET_FILE=$FS/base/db_connection
JWT_SIGNING_KEY_SECRET_FILE=$FS/base/jwt_signing_key
POSTGRES_PASSWORD_SECRET_FILE=$FS/base/postgres_password
FINANCEAPP_IMAGE_TAG=$SHA
FINANCE_SYNC_HOME=$FS
FINANCE_SYNC_PIPELINE_IMAGE=$PIPELINE
FINANCE_SYNC_GOLD_MAX_AGE_HOURS=840
FINANCE_SYNC_IMPORT_ENABLED=false
FINANCE_SYNC_AUTO_IMPORT_ENABLED=false
FINANCE_SYNC_PUBLISHER_ENABLED=false
FINANCE_SYNC_REPOSITORY_URL=ssh://github.com/$repo.git
FINANCE_SYNC_BRANCH=main
EOF
    ok 'deploy.env de staging com import e publicação desligados'

    # Pipeline image, built from the pinned digest of the Python base.
    docker pull -q python:3.13-slim-trixie >/dev/null
    local python_ref image_id
    python_ref=$(docker image inspect python:3.13-slim-trixie --format '{{index .RepoDigests 0}}')
    [[ $python_ref =~ python@sha256:[0-9a-f]{64}$ ]] || fail 'digest da imagem Python não encontrado'
    echo '...   montando a imagem do pipeline (alguns minutos)'
    docker build -q --platform linux/amd64 --build-arg PYTHON_IMAGE="$python_ref" \
        -t "$PIPELINE" -f "$REL/tools/finance-sync/pipeline/Dockerfile" "$REL" >/dev/null
    image_id=$(docker image inspect "$PIPELINE" --format '{{.Id}}')
    [[ $image_id =~ ^sha256:[0-9a-f]{64}$ ]] || fail 'ID da imagem do pipeline inválido'
    printf '%s\n' "$image_id" > "$FS/pipeline-image.id"
    printf '%s\n' "$python_ref" > "$FS/pipeline-base.ref"
    chmod 0600 "$FS/pipeline-image.id" "$FS/pipeline-base.ref"
    docker run --rm --entrypoint java "$PIPELINE" -version 2>&1 | grep -q 'version "21' || fail 'o pipeline não tem Java 21'
    [[ $(docker run --rm --entrypoint id "$PIPELINE" -u) == 10001 ]] || fail 'o pipeline não roda com UID 10001'
    docker run --rm --entrypoint python "$PIPELINE" -c 'import pypdf, cryptography' || fail 'o pipeline não lê PDF'
    ok "imagem do pipeline ${image_id:7:12}: Java 21, UID 10001, leitura de PDF"

    cat > "$FS/release.override.yml" <<EOF
services:
  migrate:
    image: $API
  api:
    image: $API
    ports: !reset []
  worker:
    image: $WORKER
EOF
    # run-pipeline.sh sources this file and uses COMPOSE_SYNC; dc is for interactive sessions.
    cat > "$FS/compose.sh" <<EOF
COMPOSE_SYNC=(docker compose -p financeapp-sync-staging --env-file $ENV -f $REL/deploy/docker-compose.yml -f $FS/release.override.yml -f $REL/deploy/finance-sync/finance-sync.override.yml)
dc() { "\${COMPOSE_SYNC[@]}" "\$@"; }
EOF
    dc config --quiet >/dev/null 2>&1 || fail 'o Compose de staging não valida (rode: source '"$FS"'/compose.sh; dc config --quiet)'
    ok 'Compose de staging válido, sem porta publicada na API'

    # Section 2: keys generated here, never printed.
    local kid hmac_kid
    kid=$(bash "$REL/deploy/finance-sync/generate-key.sh" "$S" cipher)
    hmac_kid=$(bash "$REL/deploy/finance-sync/generate-key.sh" "$S" pseudonym)
    install -m 0600 -o "$APP_UID" -g "$APP_UID" "$S/$kid.key" "$S/cipher.key"
    install -m 0600 -o "$APP_UID" -g "$APP_UID" "$S/$hmac_kid.key" "$S/pseudonym.key"
    printf 'FINANCE_SYNC_KID=%s\n' "$kid" >> "$ENV"
    ssh-keygen -q -t ed25519 -N '' -C finance-sync-staging -f "$S/deploy_ed25519"
    chown "$APP_UID:$APP_UID" "$S/deploy_ed25519"
    chmod 0600 "$S/deploy_ed25519"
    ssh-keyscan -t ed25519 github.com 2>/dev/null > "$S/known_hosts"
    [[ $(ssh-keygen -lf "$S/known_hosts" | awk '{print $2}') == "$GITHUB_ED25519" ]] \
        || fail 'a chave de host do GitHub não confere com a fingerprint oficial'
    chown "$APP_UID:$APP_UID" "$S/known_hosts"
    chmod 0600 "$S/known_hosts"
    ok "chaves de cifra ($kid) e de pseudônimos geradas"
    ok "chave de host do GitHub: $GITHUB_ED25519"

    echo
    echo 'Falta um passo seu: cadastre esta chave pública como deploy key, com "Allow write access",'
    echo "só no repo privado $repo (Settings > Deploy keys > Add deploy key):"
    echo
    cat "$S/deploy_ed25519.pub"
    echo
    echo "Confira a fingerprint acima em docs.github.com (GitHub's SSH key fingerprints)."
    echo "Depois rode: sudo bash $0 subir $meta"
}

start() {
    [[ -f $FS/release.override.yml && -f $S/known_hosts && -f $S/cipher.key ]] || fail 'rode a fase preparar antes'
    local url
    url=$(sed -n 's/^FINANCE_SYNC_REPOSITORY_URL=//p' "$ENV")
    local ssh_cmd="ssh -F /dev/null -l git -i $S/deploy_ed25519 -o BatchMode=yes -o IdentitiesOnly=yes -o IdentityAgent=none -o StrictHostKeyChecking=yes -o UserKnownHostsFile=$S/known_hosts -o GlobalKnownHostsFile=/dev/null -o ConnectTimeout=15"
    local heads
    heads=$(GIT_SSH_COMMAND=$ssh_cmd git ls-remote --heads "$url" main 2>/dev/null) \
        || fail 'a deploy key ainda não tem acesso ao repo privado'
    [[ -n $heads ]] || fail 'o repo privado não tem a branch main: crie um commit inicial nela'
    ok 'deploy key com acesso ao repo privado; branch main existe'

    # Section 3: database, cut-over backup, migrations.
    dc up -d --wait postgres >/dev/null 2>&1 || fail 'o PostgreSQL de staging não subiu'
    ok 'PostgreSQL de staging no ar (volume próprio, sem porta)'
    local backup="$SHARED/backups/finance-sync-staging/$(date -u +%Y%m%dT%H%M%SZ)"
    install -d -m 0700 "$backup"
    dc exec -T postgres sh -ec 'pg_dump -Fc -U "$POSTGRES_USER" "$POSTGRES_DB"' > "$backup/db.dump"
    [[ -s $backup/db.dump ]] || fail 'backup vazio'
    dc exec -T postgres pg_restore -l < "$backup/db.dump" > "$backup/db.toc"
    tar --numeric-owner -C "$FS" -cpf "$backup/private.tar" base secrets pipeline publisher
    ok "backup de corte em $backup"

    # Staging starts from an empty database: the release's own migrator builds the whole schema.
    dc run --rm --no-deps migrate > "$FS/migrate.log" 2>&1 || { tail -n 20 "$FS/migrate.log" >&2; fail 'migração'; }
    sql() { dc exec -T postgres sh -ec 'psql -X -q -t -A -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" "$POSTGRES_DB"'; }
    [[ $(echo "select count(*) from \"__EFMigrationsHistory\" where \"MigrationId\" = '20261222000701_AddFinanceSync';" | sql) == 1 ]] \
        || fail 'a migration AddFinanceSync não foi registrada'
    sql < "$REL/deploy/finance-sync/migration.sql" >/dev/null || fail 'migration.sql não pôde ser reaplicado'
    [[ $(echo "select count(*) from pg_tables where schemaname = 'public' and tablename in ('import_batches','import_entries','sync_outbox','sync_state');" | sql) == 4 ]] \
        || fail 'faltam tabelas do Finance Sync'
    ok 'schema completo, AddFinanceSync registrada, quatro tabelas novas; migration.sql reaplicável'

    dc up -d --no-build --wait --no-deps api worker >/dev/null 2>&1 || fail 'API ou Worker não subiram (veja: dc logs api worker)'
    dc exec -T api curl -fsS http://127.0.0.1:8080/health >/dev/null || fail 'health da API'
    [[ -z $(docker ps --filter label=com.docker.compose.project=financeapp-sync-staging --format '{{.Ports}}' | grep -- '->') ]] \
        || fail 'há porta publicada no staging'
    [[ $(dc exec -T worker printenv FinanceSync__Publisher__Enabled) == false ]] || fail 'publicação ligada'
    [[ $(dc exec -T api printenv FinanceSync__Import__Enabled) == false ]] || fail 'import ligado'
    ok 'API saudável e Worker no ar; nenhuma porta publicada; import e publicação desligados'
    echo
    echo "Seções 1 a 3 PASS. Para os próximos comandos: source $FS/compose.sh"
}

# CF picks the Compose function: dc for staging, rc for the restore rehearsal.
api_get() {
    "${CF:-dc}" exec -T api curl -sS -H @/tmp/finsync-auth -w '\n%{http_code}' "http://127.0.0.1:8080$1" < /dev/null
}

# Reads a JSON body on stdin; uses the token header once it exists.
api_post() {
    local auth=()
    [[ ${2:-} == auth ]] && auth=(-H @/tmp/finsync-auth)
    "${CF:-dc}" exec -T api curl -sS -X POST -H 'Content-Type: application/json' "${auth[@]}" \
        --data-binary @- -w '\n%{http_code}' "http://127.0.0.1:8080$1"
}

status_of() { printf '%s' "${1##*$'\n'}"; }
body_of() { printf '%s' "${1%$'\n'*}"; }
json_get() { python3 -c 'import json, sys; print(eval("json.load(sys.stdin)" + sys.argv[1]))' "$1"; }
problem() { body_of "$1" | python3 -c 'import json, sys
try: print(json.load(sys.stdin).get("title", ""))
except Exception: print("")'; }

configure() {
    local gmail_src=${1:-}
    [[ -f $FS/release.override.yml && -f $S/cipher.key ]] || fail 'rode as fases preparar e subir antes'
    [[ ! -e $S/pipeline.json ]] || fail "$S/pipeline.json já existe: confira antes de repetir"
    command -v python3 >/dev/null || fail 'python3 ausente na VM'
    dc exec -T api curl -fsS http://127.0.0.1:8080/health >/dev/null || fail 'API de staging fora do ar: rode a fase subir'

    # Gmail token from the first login, checked without printing it.
    if [[ ! -f $S/gmail.json ]]; then
        [[ -f $gmail_src ]] || fail "não achei o gmail.novo.json em '$gmail_src'"
        python3 - "$gmail_src" <<'PY' || fail 'o gmail.novo.json não tem refresh_token, client_id e client_secret'
import json, sys
data = json.load(open(sys.argv[1], encoding="utf-8"))
sys.exit(0 if all(data.get(key) for key in ("refresh_token", "client_id", "client_secret")) else 1)
PY
        install -m 0600 -o 10001 -g 10001 "$gmail_src" "$S/gmail.json"
        rm -f -- "$gmail_src"
    fi
    ok 'token do Gmail instalado para o pipeline (UID 10001, 0600); a cópia temporária foi apagada'

    local email password sender label
    read -r -p 'E-mail do usuário de teste do staging (pode ser inventado, ex.: teste@staging.local): ' email
    read -rs -p 'Senha desse usuário (12 ou mais caracteres; não aparece na tela): ' password; echo
    read -r -p 'Endereço que vai ENVIAR os e-mails sintéticos para a caixa dedicada: ' sender
    read -r -p 'Marcador (label) do Gmail na caixa dedicada, ex.: finance-sync: ' label
    [[ $email == *@* && $sender == *@* ]] || fail 'e-mail inválido'
    (( ${#password} >= 12 )) || fail 'a senha precisa de 12 ou mais caracteres'
    [[ $label =~ ^[A-Za-z0-9._/-]+$ ]] || fail 'use um marcador sem espaços'

    trap 'dc exec -T api rm -f /tmp/finsync-auth >/dev/null 2>&1 || true' EXIT
    local body response code
    body=$(EMAIL=$email PASSWORD=$password python3 -c 'import json, os
print(json.dumps({"email": os.environ["EMAIL"], "password": os.environ["PASSWORD"], "deviceName": "finance-sync-staging"}))')
    unset password
    response=$(printf '%s' "$body" | api_post /api/v1/auth/register)
    code=$(status_of "$response")
    if [[ $code == 409 ]]; then
        response=$(printf '%s' "$body" | api_post /api/v1/auth/login)
        code=$(status_of "$response")
        [[ $code == 200 ]] || fail "o usuário já existe e o login foi recusado (HTTP $code): $(problem "$response")"
        ok 'usuário de teste já existia; login feito'
    else
        [[ $code == 200 ]] || fail "cadastro recusado (HTTP $code): $(problem "$response")"
        ok 'usuário de teste criado no staging'
    fi
    unset body
    local user_id
    user_id=$(body_of "$response" | json_get '["user"]["id"]')
    body_of "$response" | json_get '["accessToken"]' | sed 's/^/Authorization: Bearer /' |
        dc exec -T api sh -ec 'umask 077; cat > /tmp/finsync-auth'
    unset response

    local accounts checking card
    accounts=$(api_get /api/v1/accounts)
    [[ $(status_of "$accounts") == 200 ]] || fail 'não consegui listar as contas'
    checking=$(body_of "$accounts" | python3 -c 'import json, sys
rows = [a for a in json.load(sys.stdin) if a["accountType"] == "checking" and a["isActive"]]
print(rows[0]["id"] if rows else "")')
    card=$(body_of "$accounts" | python3 -c 'import json, sys
rows = [a for a in json.load(sys.stdin) if a["accountType"] == "credit_card" and a["name"] == "Cartao sintetico"]
print(rows[0]["id"] if rows else "")')
    [[ -n $checking ]] || fail 'o usuário de teste não tem conta corrente'
    if [[ -z $card ]]; then
        response=$(printf '%s' '{"name":"Cartao sintetico","accountType":"credit_card","currencyCode":"BRL","openingBalance":0,"includeInNetWorth":true,"isManual":true}' |
            api_post /api/v1/accounts auth)
        [[ $(status_of "$response") == 201 ]] || fail "não consegui criar o cartão: $(problem "$response")"
        card=$(body_of "$response" | json_get '["id"]')
    fi
    ok "conta corrente $checking e cartão $card do usuário $user_id"

    local after
    after=$(date -u -d '7 days ago' +%Y/%m/%d)
    USER_ID=$user_id CHECKING=$checking CARD=$card SENDER=${sender,,} LABEL=$label AFTER=$after \
        python3 - "$S/pipeline.json" <<'PY'
import json, os, sys
env = os.environ
config = {
    "root": "/state",
    "bindings": [
        {"binding_id": "staging-conta", "institution": "nubank", "adapter": "nubank_account_csv",
         "owner_user_id": env["USER_ID"], "account_id": env["CHECKING"], "account_type": "checking"},
        {"binding_id": "staging-cartao", "institution": "nubank", "adapter": "nubank_card_invoice_pdf",
         "owner_user_id": env["USER_ID"], "account_id": env["CARD"], "account_type": "credit_card"},
    ],
    "own_counterparties": [],
    "routes": [
        {"binding_id": "staging-conta", "senders": [env["SENDER"]], "filename_pattern": "extrato-conta-2026-12[.]csv"},
        {"binding_id": "staging-cartao", "senders": [env["SENDER"]], "filename_pattern": "fatura-sintetica[.]pdf"},
    ],
    "mail": {"query": f'label:{env["LABEL"]} has:attachment after:{env["AFTER"]}', "recovery_window_hours": 72},
    "spark": {"master": "local[2]", "driver_memory": "1g", "shuffle_partitions": 2},
}
with open(sys.argv[1], "x", encoding="utf-8") as output:
    json.dump(config, output, indent=2)
    output.write("\n")
PY
    chown 10001:10001 "$S/pipeline.json"
    chmod 0600 "$S/pipeline.json"
    docker run --rm --network none -v "$S/pipeline.json:/config.json:ro" --entrypoint python "$PIPELINE" -c \
        'from pathlib import Path; from finsync.pipeline import load_config; c = load_config(Path("/config.json")); assert len(c["bindings"]) == 2 and len(c["routes"]) == 2' \
        || fail 'o pipeline não aceitou o pipeline.json'
    ok "pipeline.json aceito pelo pipeline; busca: label:$label has:attachment after:$after"

    sed -i '/^FINANCE_SYNC_USER_ID=/d; /^FINANCE_SYNC_ALLOWED_ACCOUNT_IDS=/d' "$ENV"
    printf 'FINANCE_SYNC_USER_ID=%s\nFINANCE_SYNC_ALLOWED_ACCOUNT_IDS=%s,%s\n' "$user_id" "$checking" "$card" >> "$ENV"
    ok 'deploy.env com o usuário e as contas de staging; import e publicação continuam desligados'
    echo
    echo "Envie de $sender para a caixa dedicada dois e-mails, cada um com um anexo com estes nomes exatos:"
    echo '  extrato-conta-2026-12.csv   (fixture sintética do repo)'
    echo '  fatura-sintetica.pdf        (gerado por make_synthetic_invoice.py)'
    echo "Na caixa dedicada, aplique o marcador $label aos dois."
}

# Section 6, "Backup recorrente", for the staging folder (staging has no timer to pause).
backup() {
    [[ -f $FS/compose.sh && -s $FS/pipeline/state.sqlite ]] || fail 'staging incompleto: rode as fases anteriores e o pipeline'
    # shellcheck source=/dev/null
    source "$FS/compose.sh"
    exec 9>"$FS/job.lock"
    flock 9
    ok 'lock do pipeline obtido: nenhum job roda durante a cópia'
    "${COMPOSE_SYNC[@]}" stop api worker >/dev/null 2>&1 || fail 'não consegui parar API e Worker'
    bundle=  # global: the EXIT trap runs after this function returns
    trap '[[ -n $bundle ]] && rm -rf -- "$bundle"; "${COMPOSE_SYNC[@]}" up -d --no-build --no-deps --wait api worker >/dev/null 2>&1 && echo "OK    API e Worker de volta" || echo "FALHA: suba API e Worker com: dc up -d --no-build --no-deps --wait api worker" >&2' EXIT
    ok 'API e Worker parados: nenhuma escrita no banco durante a cópia'

    local backup
    backup="$SHARED/backups/finance-sync/$(basename "$FS")/$(date -u +%Y%m%dT%H%M%SZ)"
    install -d -m 0700 "$(dirname "$backup")"
    mkdir -m 0700 "$backup"
    bundle=$(mktemp -d)
    install -d -m 0700 "$bundle/base-secrets" "$bundle/compose-files"
    cp -pL -- "$ENV" "$bundle/deploy.env"
    cp -p -- "$FS/pipeline-image.id" "$FS/current.anterior" "$bundle/"
    declare -p COMPOSE_SYNC > "$bundle/compose.sh"
    git -c safe.directory="$REL" -C "$REL" rev-parse HEAD > "$bundle/release.sha"
    local i n=0 file number
    for ((i = 0; i < ${#COMPOSE_SYNC[@]}; i++)); do
        if [[ ${COMPOSE_SYNC[i]} == -f ]]; then
            file=${COMPOSE_SYNC[i + 1]}
            printf '%s\n' "$file" >> "$bundle/compose-files/origens.txt"
            printf -v number '%03d' "$((++n))"
            cp -pL -- "$file" "$bundle/compose-files/$number.yml"
        fi
    done
    (( n == 3 )) || fail "esperava 3 arquivos Compose no COMPOSE_SYNC, achei $n"

    "${COMPOSE_SYNC[@]}" config --format json | python3 -c 'import json, sys; secrets = json.load(sys.stdin)["secrets"]
for name in ("db_connection", "jwt_signing_key", "postgres_password"):
    print(secrets[name]["file"])' > "$bundle/base-secrets/origens.txt"
    local base_paths base_names=(db_connection jwt_signing_key postgres_password)
    mapfile -t base_paths < "$bundle/base-secrets/origens.txt"
    (( ${#base_paths[@]} == 3 )) || fail 'não achei os três segredos base no Compose'
    for i in "${!base_names[@]}"; do
        cp -pL -- "${base_paths[i]}" "$bundle/base-secrets/${base_names[i]}"
    done

    local kid secret
    kid=$(sed -n 's/^FINANCE_SYNC_KID=//p' "$bundle/deploy.env")
    [[ $kid =~ ^cipher-[0-9a-f]{16}$ ]] || fail 'FINANCE_SYNC_KID ausente ou inválido no deploy.env'
    cmp -s "$S/$kid.key" "$S/cipher.key" || fail 'cipher.key não é a chave do kid ativo'
    for secret in pipeline.json gmail.json pseudonym.key deploy_ed25519 known_hosts; do
        [[ -s $S/$secret ]] || fail "falta $secret em secrets"
    done
    ok "pacote privado montado: env, Compose (3 arquivos), segredos base, kid $kid"

    "${COMPOSE_SYNC[@]}" exec -T postgres sh -ec 'pg_dump -Fc -U "$POSTGRES_USER" "$POSTGRES_DB"' > "$backup/db.dump"
    [[ -s $backup/db.dump ]] || fail 'dump vazio'
    "${COMPOSE_SYNC[@]}" exec -T postgres pg_restore -l < "$backup/db.dump" > "$backup/db.toc"
    "${COMPOSE_SYNC[@]}" exec -T postgres sh -ec 'psql -XAt -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" "$POSTGRES_DB"' \
        > "$backup/db.check" <<'SQL'
SELECT count(*) FROM import_batches;
SELECT count(*) FROM import_entries;
SELECT "UserId", "Revision", "PublishedRevision" FROM sync_state ORDER BY "UserId";
SQL
    tar --numeric-owner -cpf "$backup/private.tar" -C "$bundle" . -C "$FS" secrets pipeline publisher
    (cd "$backup" && sha256sum db.dump db.check private.tar > SHA256SUMS)
    ok "banco: $(sed -n 1p "$backup/db.check") lotes, $(sed -n 2p "$backup/db.check") lançamentos importados; revisão $(sed -n 3p "$backup/db.check" | cut -d'|' -f2-3 | tr '|' '/') (atual/publicada)"
    ok "backup completo em $backup"
    echo
    echo "Próximo: sudo bash $0 ensaiar $meta $backup"
}

# Section 8 with the staging copy: new Compose project, empty database, throwaway folder; flags off, no Worker.
rehearse() {
    local backup=${1:-}
    [[ -n $backup ]] || backup=$(ls -1d "$SHARED/backups/finance-sync/$(basename "$FS")"/*/ 2>/dev/null | tail -n 1)
    backup=${backup%/}
    [[ -f $backup/SHA256SUMS && -f $backup/private.tar ]] || fail 'não achei um backup completo: rode a fase backup'
    (cd "$backup" && sha256sum --quiet -c SHA256SUMS) || fail 'o manifesto SHA256SUMS não confere'
    ok "manifesto do backup confere ($(basename "$backup"))"

    RESTORE=$(mktemp -d "$SHARED/finance-sync-restore.XXXXXXXX")
    PROJECT=$(basename "$RESTORE" | tr '[:upper:].' '[:lower:]-')
    rc() { docker compose -p "$PROJECT" --env-file "$RESTORE/deploy.env" -f "$REL/deploy/docker-compose.yml" \
        -f "$RESTORE/compose-files/002.yml" -f "$RESTORE/compose-files/003.yml" -f "$RESTORE/isolamento.override.yml" "$@"; }
    trap 'rc exec -T api rm -f /tmp/finsync-auth >/dev/null 2>&1; rc down -v --remove-orphans >/dev/null 2>&1; rm -rf -- "$RESTORE"; echo "OK    ensaio desmontado: projeto, volume e pasta temporária apagados (o backup fica)"' EXIT

    local toc=$RESTORE/private.toc entry
    tar -tf "$backup/private.tar" > "$toc"
    ! grep -Eq '^/|(^|/)\.\.(/|$)' "$toc" || fail 'o arquivo tem caminho absoluto ou ..'
    for entry in ./deploy.env ./compose.sh ./release.sha ./compose-files/origens.txt ./compose-files/001.yml \
        ./compose-files/002.yml ./compose-files/003.yml ./base-secrets/db_connection ./base-secrets/jwt_signing_key \
        ./base-secrets/postgres_password secrets/cipher.key pipeline/state.sqlite publisher/; do
        grep -qxF -- "$entry" "$toc" || fail "falta $entry na cópia"
    done
    ok 'cópia com env, compose.sh, release.sha, 3 Compose em ordem, 3 segredos base, secrets, pipeline e publisher'

    tar --numeric-owner -C "$RESTORE" -xpf "$backup/private.tar" || fail 'extração'
    tar --numeric-owner -C "$RESTORE" -dpf "$backup/private.tar" >/dev/null || fail 'os arquivos extraídos diferem da cópia'
    local kid
    kid=$(sed -n 's/^FINANCE_SYNC_KID=//p' "$RESTORE/deploy.env")
    [[ $kid =~ ^cipher-[0-9a-f]{16}$ ]] || fail 'kid inválido no env restaurado'
    cmp -s "$RESTORE/secrets/$kid.key" "$RESTORE/secrets/cipher.key" || fail 'o par kid/cipher.key não confere'
    python3 - "$RESTORE/pipeline/state.sqlite" <<'PY' || fail 'state.sqlite restaurado não está íntegro'
import sqlite3, sys
from pathlib import Path
with sqlite3.connect(Path(sys.argv[1]).as_uri() + "?mode=ro", uri=True) as db:
    sys.exit(0 if db.execute("PRAGMA integrity_check").fetchall() == [("ok",)] else 1)
PY
    [[ $(stat -c %u "$RESTORE/secrets/cipher.key") == "$APP_UID" && $(stat -c %u "$RESTORE/pipeline") == 10001 ]] \
        || fail 'donos não preservados na extração'
    ok 'extração idêntica à cópia, donos e modos preservados, par do kid íntegro, SQLite íntegro'

    [[ $(cat "$RESTORE/release.sha") == "$SHA" ]] || fail "o backup é do release $(cut -c1-7 "$RESTORE/release.sha"): use o release.json dele"
    cmp -s "$RESTORE/compose-files/001.yml" "$REL/deploy/docker-compose.yml" || fail 'o Compose base difere do checkout do release'
    cmp -s "$RESTORE/compose-files/003.yml" "$REL/deploy/finance-sync/finance-sync.override.yml" || fail 'o override do Finance Sync difere do checkout'
    cat > "$RESTORE/isolamento.override.yml" <<'YAML'
services:
  api:
    ports: !reset []
  postgres:
    ports: !reset []
YAML
    # Everything points at the throwaway copy. Automatic import is off too (the RUNBOOK block predates it).
    export FINANCE_SYNC_HOME=$RESTORE
    export FINANCE_SYNC_IMPORT_ENABLED=false FINANCE_SYNC_AUTO_IMPORT_ENABLED=false FINANCE_SYNC_PUBLISHER_ENABLED=false
    export DB_CONNECTION_SECRET_FILE=$RESTORE/base-secrets/db_connection
    export JWT_SIGNING_KEY_SECRET_FILE=$RESTORE/base-secrets/jwt_signing_key
    export POSTGRES_PASSWORD_SECRET_FILE=$RESTORE/base-secrets/postgres_password
    rc config --format json 2>/dev/null | RESTORE=$RESTORE PROJECT=$PROJECT python3 -c '
import json, os, sys
cfg, root, project = json.load(sys.stdin), os.environ["RESTORE"], os.environ["PROJECT"]
bad = []
for name, svc in cfg["services"].items():
    if svc.get("ports"): bad.append(f"porta publicada em {name}")
    for vol in svc.get("volumes", []):
        if vol.get("type") == "bind" and not vol["source"].startswith(root): bad.append(f"mount fora do ensaio em {name}")
for name, sec in cfg.get("secrets", {}).items():
    if not sec.get("file", "").startswith(root): bad.append(f"segredo {name} fora do ensaio")
for name, vol in cfg.get("volumes", {}).items():
    if not vol.get("name", "").startswith(project + "_"): bad.append(f"volume {name} compartilhado")
env = {k: v for s in ("api", "worker") for k, v in cfg["services"][s]["environment"].items()}
for flag in ("FinanceSync__Import__Enabled", "FinanceSync__Import__Auto__Enabled", "FinanceSync__Publisher__Enabled"):
    if env.get(flag) != "false": bad.append(f"{flag} ligado")
print("\n".join(bad)); sys.exit(1 if bad else 0)' || fail 'o Compose do ensaio não está isolado (veja as linhas acima)'
    ok "projeto $PROJECT isolado: volumes, mounts e segredos só da cópia, sem portas, import, auto import e publicação desligados"

    rc up -d --wait postgres >/dev/null 2>&1 || fail 'o PostgreSQL do ensaio não subiu'
    rc exec -T postgres sh -ec \
        'pg_restore --exit-on-error --single-transaction --no-owner --no-acl -U "$POSTGRES_USER" -d "$POSTGRES_DB"' \
        < "$backup/db.dump" || fail 'pg_restore'
    rc exec -T postgres sh -ec 'psql -XAt -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" "$POSTGRES_DB"' \
        > "$RESTORE/db.check" <<'SQL'
SELECT count(*) FROM import_batches;
SELECT count(*) FROM import_entries;
SELECT "UserId", "Revision", "PublishedRevision" FROM sync_state ORDER BY "UserId";
SQL
    cmp -s "$backup/db.check" "$RESTORE/db.check" || fail 'totais e revisões restaurados diferem da cópia'
    ok 'banco restaurado num volume novo: mesmos totais de lotes e lançamentos e mesmas revisões'

    rc up -d --no-build --no-deps --wait api >/dev/null 2>&1 || fail 'a API do ensaio não subiu'
    rc exec -T api curl -fsS http://127.0.0.1:8080/health >/dev/null || fail 'health da API do ensaio'
    local email password body response before after
    read -r -p 'E-mail do usuário de teste do staging: ' email
    read -rs -p 'Senha dele (não aparece na tela): ' password; echo
    body=$(EMAIL=$email PASSWORD=$password python3 -c 'import json, os
print(json.dumps({"email": os.environ["EMAIL"], "password": os.environ["PASSWORD"], "deviceName": "finance-sync-restore"}))')
    unset password
    CF=rc
    response=$(printf '%s' "$body" | api_post /api/v1/auth/login)
    unset body
    [[ $(status_of "$response") == 200 ]] || fail "login na API restaurada recusado (HTTP $(status_of "$response")): $(problem "$response")"
    body_of "$response" | json_get '["accessToken"]' | sed 's/^/Authorization: Bearer /' |
        rc exec -T api sh -ec 'umask 077; cat > /tmp/finsync-auth'
    unset response
    response=$(api_get /api/v1/accounts)
    [[ $(status_of "$response") == 200 ]] || fail 'leitura autenticada das contas'
    before=$(body_of "$response" | python3 -c 'import json, sys; print(len(json.load(sys.stdin)))')
    response=$(printf '%s' '{"name":"Ensaio restauracao","accountType":"checking","currencyCode":"BRL","openingBalance":0,"includeInNetWorth":false,"isManual":true}' |
        api_post /api/v1/accounts auth)
    [[ $(status_of "$response") == 201 ]] || fail "escrita no banco restaurado recusada: $(problem "$response")"
    after=$(body_of "$(api_get /api/v1/accounts)" | python3 -c 'import json, sys; print(len(json.load(sys.stdin)))')
    (( after == before + 1 )) || fail 'a escrita não apareceu na leitura seguinte'
    ok "API restaurada: health, login com o JWT restaurado, leitura ($before contas) e uma escrita no banco do ensaio"
    echo
    echo 'Seção 8 PASS com a cópia de staging.'
}

case $phase in
    preparar) prepare "${3:-}" ;;
    subir) start ;;
    configurar) configure "${3:-}" ;;
    backup) backup ;;
    ensaiar) rehearse "${3:-}" ;;
esac
