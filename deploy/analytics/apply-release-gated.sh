#!/usr/bin/env bash
# One-time staging promotion of the CI-approved analytics release.
set -Eeuo pipefail
umask 077

mode=${1:-}
[[ $mode == --check || $mode == --apply ]] || { echo 'Usage: apply-release-gated.sh --check|--apply' >&2; exit 2; }
[[ $(id -u) == 0 ]] || { echo 'Run with interactive sudo on the guest.' >&2; exit 2; }

commit=b1da7526c3c6d003bec2dd449f938d1db4a8f5b0
run_id=48901773779
api=ghcr.io/valo793/financeapp-api@sha256:9e33719661d55ea9823acc432f2a092ffb5b80f6dea3cea7eafe40d5a13c7599
worker=ghcr.io/valo793/financeapp-worker@sha256:8164a24e80cebed5a7bd7c830bba8c929b8aff308e982d1bf9bb0e040ed32698
shared=/srv/apps/financeapp/shared
old=$shared/worker-repair.override.yml
new=$shared/analytics-b1da752.override.yml
receipt=$shared/analytics-b1da752.receipt
backup_dir=/srv/backups/financeapp
expected_release=/srv/apps/financeapp/releases/b11e019de1908e503bc7899fc2cae265d639e794
base=$expected_release/deploy/docker-compose.yml
env_file=$shared/deploy.env

fail() {
    echo "Gate failed: $*" >&2
    if [[ ${rollback_needed:-no} == yes ]]; then rollback 1; fi
    exit 1
}
[[ $(readlink -f /srv/apps/financeapp/current) == "$expected_release" ]] || fail 'baseline release changed'
for file in "$old" "$base" "$env_file"; do
    [[ -f $file && ! -L $file ]] || fail "required file missing or symlinked: $file"
done
[[ -d $backup_dir && ! -L $backup_dir ]] || fail 'backup directory invalid'
[[ ! -e $new && ! -e $receipt ]] || fail 'candidate already staged; inspect before retry'
command -v docker >/dev/null || fail 'Docker unavailable'
docker compose version >/dev/null || fail 'Compose unavailable'
[[ $(docker inspect --format '{{.State.Health.Status}}' financeapp-api-1) == healthy ]] || fail 'API not healthy'
[[ $(docker inspect --format '{{.State.Health.Status}}' financeapp-postgres-1) == healthy ]] || fail 'database not healthy'
[[ $(docker inspect --format '{{.Config.Image}}' financeapp-api-1) == financeapp-api:b11e019de1908e503bc7899fc2cae265d639e794 ]] || fail 'API image changed'
[[ $(docker inspect --format '{{.Config.Image}}' financeapp-worker-1) == ghcr.io/valo793/financeapp-worker@sha256:20d112adbf6fbe0b897548816f6938dcfbf01b14bc414fa87c6788ebdf38239b ]] || fail 'worker repair changed'
port=$(docker port financeapp-api-1 8080/tcp)
[[ $port == 127.0.0.1:18081 ]] || fail 'API port changed'
[[ -z $(docker port financeapp-postgres-1) ]] || fail 'database port published'
volume=$(docker inspect --format '{{range .Mounts}}{{if eq .Destination "/var/lib/postgresql/data"}}{{.Name}}{{end}}{{end}}' financeapp-postgres-1)
[[ $volume == financeapp_postgres_data ]] || fail 'database volume changed'
available=$(df -PB1 "$backup_dir" | awk 'NR==2 {print $4}')
[[ $available =~ ^[0-9]+$ && $available -gt 1073741824 ]] || fail 'less than 1 GiB free for backup'
echo "Preflight PASS: CI run $run_id, baseline, worker repair, volume, loopback and backup space."
[[ $mode == --check ]] && exit 0

rollback_needed=no
rollback() {
    result=${1:-$?}
    trap - ERR
    if [[ $rollback_needed == yes ]]; then
        echo 'Apply failed; restoring previous API and repaired worker images.' >&2
        docker compose --env-file "$env_file" -f "$base" -f "$old" up -d --no-deps --no-build --pull never api worker || true
    fi
    exit "$result"
}
trap 'rollback $?' ERR

docker pull "$api"
docker pull "$worker"
for entry in "api:$api" "worker:$worker"; do
    image=${entry#*:}
    [[ $(docker image inspect --format '{{index .Config.Labels "org.opencontainers.image.revision"}}' "$image") == "$commit" ]] || fail 'image commit label mismatch'
    [[ $(docker image inspect --format '{{index .Config.Labels "io.github.actions.run-id"}}' "$image") == "$run_id" ]] || fail 'image CI run label mismatch'
done

temp=$(mktemp "$shared/.analytics-override.XXXXXX")
cat > "$temp" <<YAML
services:
  migrate:
    image: $api
  api:
    image: $api
  worker:
    image: $worker
YAML
docker compose --env-file "$env_file" -f "$base" -f "$temp" config --quiet
mv -- "$temp" "$new"
chmod 0600 "$new"
compose=(docker compose --env-file "$env_file" -f "$base" -f "$new")

backup=$backup_dir/analytics-$commit-$(date -u +%Y%m%dT%H%M%SZ).dump
docker exec -u postgres financeapp-postgres-1 pg_dump -Fc -U financeapp -d financeapp > "$backup"
[[ -s $backup ]] || fail 'backup empty'
tables=$(docker exec -i -u postgres financeapp-postgres-1 pg_restore --list < "$backup" | grep -c 'TABLE DATA')
[[ $tables -gt 10 ]] || fail 'backup table count too small'
sha256sum "$backup"

positions=$(mktemp "$backup_dir/.positions.XXXXXX")
docker exec -u postgres financeapp-postgres-1 psql -U financeapp -d financeapp -At -v ON_ERROR_STOP=1 -c 'select "Id", trim_scale("Quantity"), trim_scale("AveragePrice") from investments order by 1' > "$positions"
rollback_needed=yes
"${compose[@]}" stop api worker
"${compose[@]}" run --rm --no-deps migrate
docker exec -u postgres financeapp-postgres-1 psql -U financeapp -d financeapp -At -v ON_ERROR_STOP=1 -c 'select "Id", trim_scale("Quantity"), trim_scale("AveragePrice") from investments order by 1' | diff - "$positions"
"${compose[@]}" up -d --no-deps --no-build --pull never api worker

healthy=no
for _ in $(seq 1 45); do
    if [[ $(curl -sS -o /dev/null -w '%{http_code}' --max-time 3 http://127.0.0.1:18081/health || true) == 200 ]]; then healthy=yes; break; fi
    sleep 2
done
[[ $healthy == yes ]] || fail 'new API healthcheck timed out'
[[ $(curl -sS -o /dev/null -w '%{http_code}' --max-time 5 http://127.0.0.1:18081/api/v1/analytics/overview) == 401 ]] || fail 'protected endpoint did not return 401'
[[ $(curl -sS -o /dev/null -w '%{http_code}' --max-time 5 http://127.0.0.1:18081/openapi/v1.json) == 404 ]] || fail 'OpenAPI unexpectedly exposed'
[[ $(docker inspect --format '{{.Config.Image}}' financeapp-api-1) == "$api" ]] || fail 'API digest diverged'
[[ $(docker inspect --format '{{.Config.Image}}' financeapp-worker-1) == "$worker" ]] || fail 'worker digest diverged'
[[ $(docker inspect --format '{{.State.Health.Status}}' financeapp-postgres-1) == healthy ]] || fail 'database unhealthy'
[[ $(docker inspect --format '{{.State.Status}}' financeapp-worker-1) == running ]] || fail 'worker not running'
[[ $(docker inspect --format '{{range .Mounts}}{{if eq .Destination "/var/lib/postgresql/data"}}{{.Name}}{{end}}{{end}}' financeapp-postgres-1) == "$volume" ]] || fail 'database volume changed'
[[ $(readlink -f /srv/apps/financeapp/current) == "$expected_release" ]] || fail 'release pointer changed'
printf 'commit=%s\nrun_id=%s\napi=%s\nworker=%s\nbackup=%s\n' "$commit" "$run_id" "$api" "$worker" "$backup" > "$receipt"
chmod 0600 "$receipt"
rm -f -- "$positions"
rollback_needed=no
trap - ERR
echo "Deploy PASS: $commit; API 200, protected route 401, worker running, database volume preserved."
