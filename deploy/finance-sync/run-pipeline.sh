#!/usr/bin/env bash
set -euo pipefail
umask 077

shared=/srv/apps/financeapp/shared
home="$shared/${1:-finance-sync}"
case "$home" in
  "$shared/finance-sync") name=finance-sync-scheduled ;;
  "$shared/finance-sync-staging") name=finance-sync-staging-manual ;;
  *) exit 2 ;;
esac
exec 9>"$home/job.lock"
flock --nonblock --conflict-exit-code 75 9 || {
    status=$?
    if (( status == 75 )); then
        printf 'finance-sync: execução em andamento\n'
        exit 0
    fi
    exit "$status"
}

cd "$home"
# O arquivo privado contém somente o array COMPOSE_SYNC.
source "$home/compose.sh"
# Valida a imagem efetivamente resolvida pelo Compose, inclusive overrides.
if ! IFS= read -r approved < "$home/pipeline-image.id" ||
   [[ ! "$approved" =~ ^sha256:[0-9a-f]{64}$ ]] ||
   ! image=$("${COMPOSE_SYNC[@]}" --profile finance-sync config --format json 2>/dev/null |
     python3 -c 'import json, sys; print(json.load(sys.stdin)["services"]["finance-sync-pipeline"]["image"])' 2>/dev/null) ||
   ! actual=$(docker image inspect --format '{{.Id}}' "$image" 2>/dev/null) ||
   [[ "$actual" != "$approved" ]]; then
  printf 'finance-sync: imagem do pipeline ausente ou diferente da aprovada\n' >&2
  exit 5
fi

# Remove apenas o contêiner descartável com nome reservado para este job.
cleanup() {
    docker rm -f "$name" >/dev/null 2>&1 || true
}
trap cleanup EXIT
trap 'exit 143' TERM
trap 'exit 130' INT
cleanup
timeout --kill-after=30s 15m "${COMPOSE_SYNC[@]}" run --rm -T --no-deps --name "$name" finance-sync-pipeline
