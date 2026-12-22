#!/usr/bin/env bash
set -euo pipefail
umask 077

shared=/srv/apps/financeapp/shared
home="$shared/finance-sync"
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
name=finance-sync-scheduled
# Remove apenas o contêiner descartável com nome reservado para este job.
cleanup() {
    docker rm -f "$name" >/dev/null 2>&1 || true
}
trap cleanup EXIT
trap 'exit 143' TERM
trap 'exit 130' INT
cleanup
timeout --kill-after=30s 15m "${COMPOSE_SYNC[@]}" run --rm -T --no-deps --name "$name" finance-sync-pipeline
