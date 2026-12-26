#!/usr/bin/env bash
# Finance Sync staging: RUNBOOK sections 1 to 3 in two phases, run as root on the VM.
#   preparar RELEASE_JSON OWNER/REPO  -> staging folder, env, pipeline image, keys (sections 1 and 2)
#   subir    RELEASE_JSON             -> deploy key check, backup, migrations, API and Worker (section 3)
# Prints only checks: no secret is written to the terminal. Production (project financeapp) is not touched.
set -Eeuo pipefail
umask 077

fail() { echo "FALHA: $*" >&2; exit 1; }
ok() { echo "OK    $*"; }
usage() { echo 'Uso: staging-setup.sh preparar RELEASE_JSON OWNER/REPO | subir RELEASE_JSON' >&2; exit 2; }

phase=${1:-}
meta=${2:-}
[[ $phase == preparar || $phase == subir ]] || usage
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

case $phase in
    preparar) prepare "${3:-}" ;;
    subir) start ;;
esac
