#!/usr/bin/env bash
# Run the uploaded file, never stream this script into `ssh ... bash -s`.
set -Eeuo pipefail
umask 077
exec </dev/null
trap 'echo "VPS deployment failed at line $LINENO; release smoke did not pass." >&2' ERR

: "${VPS_DEPLOY_PATH:?Set VPS_DEPLOY_PATH}"
: "${GIT_SHA:?Set GIT_SHA}"
[[ "$VPS_DEPLOY_PATH" = /* && "$GIT_SHA" =~ ^[a-f0-9]{40}$ ]]
for variable in API_IMAGE TICKET_ISSUANCE_WORKER_IMAGE FRONTEND_IMAGE QR_KEY_INIT_IMAGE; do
  image="${!variable:?Set all four release image digests}"
  if [[ ! "$image" =~ ^ghcr\.io/[a-z0-9_./-]+@sha256:[a-f0-9]{64}$ ]]; then
    echo "$variable must be a full immutable GHCR image reference." >&2
    exit 1
  fi
done
export API_IMAGE TICKET_ISSUANCE_WORKER_IMAGE FRONTEND_IMAGE QR_KEY_INIT_IMAGE GIT_SHA
export ASPNETCORE_ENVIRONMENT=Production DEPLOYMENT_TIER=production MIGRATIONS_APPLY_ON_STARTUP=false
# Do not inherit local-db/extras profiles from a caller or dotenv file.
export COMPOSE_PROFILES=

cd "$VPS_DEPLOY_PATH/production"
exec 9>"$VPS_DEPLOY_PATH/.deploy.lock"
flock -n 9 || { echo "Another VPS deployment is running." >&2; exit 1; }
if [[ ! -s .env.vps ]]; then
  echo "Prepare production/.env.vps on the VPS before deploying (see vps/README.md)." >&2
  exit 1
fi
chmod 600 .env.vps

dc() {
  # Retain the existing project's persistent keys/media/broker volumes.
  docker compose --env-file .env.vps -p ticketing-platform \
    -f docker-compose.yml -f docker-compose.vps.yml \
    -f docker-compose.vps.external-db.yml "$@"
}

dc_backend_maintenance() {
  # One-off backend containers need a dynamic IP alongside the live API.
  # Never use this override for runtime up or enable --use-aliases on a run.
  dc -f docker-compose.vps.maintenance.yml "$@"
}

echo "Validating external PostgreSQL VPS configuration for $GIT_SHA"
# Never print rendered configuration: it contains production credentials.
dc config -q
dc_backend_maintenance config -q
dc pull backend ticket-issuance-worker frontend qr-key-init \
  data-protection-keys-init auth-certificate-store-init redis rabbitmq db-backup

# Check the PFX as the actual application user before stopping a running release.
dc_backend_maintenance run --rm --no-deps --pull never -T --interactive=false --entrypoint /bin/sh backend -ec \
  'test -s /run/auth-secrets/openiddict-signing.pfx && test -r /run/auth-secrets/openiddict-signing.pfx || { echo "OpenIddict PFX is missing or unreadable by the application user." >&2; exit 1; }'

# This is a single-replica deployment with a maintenance window for backup/migrate.
# A failed backup/migration must leave the job red; do not auto-rollback a schema.
dc stop backend ticket-issuance-worker
mkdir -p "$VPS_DEPLOY_PATH/backups"
chmod 700 "$VPS_DEPLOY_PATH/backups"
backup_partial="$(mktemp --suffix=.dump.partial "$VPS_DEPLOY_PATH/backups/ticketing-before-$GIT_SHA-XXXXXXXX")"
echo "Backing up external PostgreSQL before migration"
# The maintenance service uses the SAME dotenv interpolation/DB endpoint as the API.
# Its password stays in container env, and stdin is explicitly disabled.
dc run --rm --no-deps --pull never -T --interactive=false db-backup > "$backup_partial"
test -s "$backup_partial"
dc run --rm --no-deps --pull never -T --interactive=false \
  --volume "$backup_partial:/backup.dump:ro" db-backup pg_restore --list /backup.dump >/dev/null
backup_file="${backup_partial%.partial}"
mv "$backup_partial" "$backup_file"
echo "External PostgreSQL backup verified: $backup_file"

dc up -d --no-build --wait --wait-timeout 180 redis rabbitmq
# Let Compose run the QR/key-permission init dependencies before the migration host.
dc_backend_maintenance run --rm --pull never -T --interactive=false backend --migrate
dc up -d --no-build backend ticket-issuance-worker frontend

for service in backend ticket-issuance-worker frontend; do
  case "$service" in
    backend) expected_image="$API_IMAGE" ;;
    ticket-issuance-worker) expected_image="$TICKET_ISSUANCE_WORKER_IMAGE" ;;
    frontend) expected_image="$FRONTEND_IMAGE" ;;
  esac
  container_id="$(dc ps -q "$service")"
  test -n "$container_id"
  test "$(docker inspect --format='{{.Config.Image}}' "$container_id")" = "$expected_image"
  image_sha="$(docker inspect --format='{{index .Config.Labels "org.opencontainers.image.revision"}}' "$container_id")"
  test "$image_sha" = "$GIT_SHA"
  docker inspect --format='{{range .Config.Env}}{{println .}}{{end}}' "$container_id" | grep -Fx "GIT_SHA=$GIT_SHA" >/dev/null
  echo "$service: running $image_sha"
done

for service in backend ticket-issuance-worker; do
  container_id="$(dc ps -q "$service")"
  for attempt in $(seq 1 90); do
    health="$(docker inspect --format='{{if .State.Health}}{{.State.Health.Status}}{{else}}none{{end}}' "$container_id")"
    if [[ "$health" = healthy ]]; then break; fi
    if [[ "$attempt" = 90 ]]; then
      echo "$service did not become healthy." >&2
      exit 1
    fi
    sleep 2
  done
done

# The API has no published host port. Test the Nginx proxy, bypassing Caddy's
# temporary 'HTTPS ready' response. Use the production host/proto for auth guards.
public_url="$(dc exec -T --interactive=false backend printenv Frontend__BaseUrl)"
[[ "$public_url" =~ ^https://[^/?#[:space:]]+$ ]]
frontend_host="$(dc port frontend 80)"
[[ "$frontend_host" =~ ^127\.0\.0\.1:[0-9]+$ ]]
smoke_url="http://$frontend_host"
curl_args=(--fail --silent --show-error --connect-timeout 5 --max-time 15
  --retry 5 --retry-delay 2 --retry-all-errors
  --header "Host: ${public_url#https://}" --header 'X-Forwarded-Proto: https')
version="$(curl "${curl_args[@]}" "$smoke_url/health/version")"
grep -Eq "\"gitSha\"[[:space:]]*:[[:space:]]*\"$GIT_SHA\"" <<< "$version"
curl "${curl_args[@]}" "$smoke_url/health/live" >/dev/null
curl "${curl_args[@]}" "$smoke_url/health/ready" >/dev/null
# Read the whole response before grep, avoiding a curl SIGPIPE with pipefail.
frontend_html="$(curl "${curl_args[@]}" "$smoke_url/")"
grep -q '<div id="root"></div>' <<< "$frontend_html"
echo "Production smoke passed for $GIT_SHA using $API_IMAGE"
