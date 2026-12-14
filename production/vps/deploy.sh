#!/usr/bin/env bash
# Run the uploaded file, never stream this script into `ssh ... bash -s`.
set -Eeuo pipefail
umask 077
exec </dev/null
trap 'echo "VPS deployment failed at line $LINENO; release smoke did not pass." >&2' ERR

: "${VPS_DEPLOY_PATH:?Set VPS_DEPLOY_PATH}"
: "${RELEASE_GIT_SHA:?Set RELEASE_GIT_SHA to the configuration release commit}"
[[ "$VPS_DEPLOY_PATH" = /* && "$RELEASE_GIT_SHA" =~ ^[a-f0-9]{40}$ ]]
for variable in API_GIT_SHA WORKER_GIT_SHA FRONTEND_GIT_SHA QR_KEY_INIT_GIT_SHA; do
  revision="${!variable:?Set every component source revision from the release manifest}"
  [[ "$revision" =~ ^[a-f0-9]{40}$ ]] || { echo "$variable must be a full source commit SHA." >&2; exit 1; }
done
for variable in API_IMAGE TICKET_ISSUANCE_WORKER_IMAGE FRONTEND_IMAGE QR_KEY_INIT_IMAGE; do
  image="${!variable:?Set all four release image digests}"
  if [[ ! "$image" =~ ^ghcr\.io/[a-z0-9_./-]+@sha256:[a-f0-9]{64}$ ]]; then
    echo "$variable must be a full immutable GHCR image reference." >&2
    exit 1
  fi
done
# GIT_SHA in the base Compose belongs to image code, not this config release.
# The scoped override below gives each service its own original source revision.
export API_IMAGE TICKET_ISSUANCE_WORKER_IMAGE FRONTEND_IMAGE QR_KEY_INIT_IMAGE
export GIT_SHA="$API_GIT_SHA"
export ASPNETCORE_ENVIRONMENT=Production DEPLOYMENT_TIER=production MIGRATIONS_APPLY_ON_STARTUP=false
# Do not inherit local-db/extras profiles from a caller or dotenv file.
export COMPOSE_PROFILES=
# Seq remains an explicit opt-in; its gate is evaluated only after .env.vps is
# verified below, so the default deployment never enables the Seq profile.

cd "$VPS_DEPLOY_PATH/production"
exec 9>"$VPS_DEPLOY_PATH/.deploy.lock"
flock -n 9 || { echo "Another VPS deployment is running." >&2; exit 1; }
if [[ ! -s .env.vps ]]; then
  echo "Prepare production/.env.vps on the VPS before deploying (see vps/README.md)." >&2
  exit 1
fi
chmod 600 .env.vps

# Read only the whitelisted Seq gate values from .env.vps. Do not source the
# whole file: it contains unrelated production secrets. Values already present
# in the process environment take precedence over the dotenv file.
read_env_vps_value() {
  local key="$1" value=""
  value="$(grep -E "^${key}=" .env.vps | tail -n 1 | cut -d= -f2- || true)"
  value="${value%$'\r'}"
  # Remove one pair of surrounding single or double quotes, matching dotenv.
  if [[ ( ${#value} -ge 2 && "$value" == \'*\' ) || ( ${#value} -ge 2 && "$value" == \"*\" ) ]]; then
    value="${value:1:${#value}-2}"
  fi
  printf '%s' "$value"
}
if [[ -z "${SEQ_DEPLOY_ENABLED:-}" ]]; then
  SEQ_DEPLOY_ENABLED="$(read_env_vps_value SEQ_DEPLOY_ENABLED)"
fi
if [[ -z "${SEQ_IMAGE:-}" ]]; then
  SEQ_IMAGE="$(read_env_vps_value SEQ_IMAGE)"
fi
export SEQ_DEPLOY_ENABLED SEQ_IMAGE

# Seq stays opt-in even if a Seq variable is present in .env.vps. Operators must
# explicitly set SEQ_DEPLOY_ENABLED=true to request the pilot; the default
# deployment never pulls or starts Seq.
SEQ_DEPLOY_ENABLED="${SEQ_DEPLOY_ENABLED:-false}"
case "$SEQ_DEPLOY_ENABLED" in
  true|false) ;;
  *) echo "SEQ_DEPLOY_ENABLED must be true or false." >&2; exit 1 ;;
esac
if [[ "$SEQ_DEPLOY_ENABLED" == true ]]; then
  export COMPOSE_PROFILES=seq
  # The Compose fallback exists only so configuration can be validated while
  # the pilot remains off. A real pilot must supply an immutable digest.
  if [[ ! "${SEQ_IMAGE:-}" =~ ^datalust/seq@sha256:[a-f0-9]{64}$ ]]; then
    echo "SEQ_IMAGE must be an immutable datalust/seq@sha256 digest when Seq is enabled." >&2
    exit 1
  fi
fi

mkdir -p "$VPS_DEPLOY_PATH/releases"
chmod 700 "$VPS_DEPLOY_PATH/releases"
release_override="$VPS_DEPLOY_PATH/releases/$RELEASE_GIT_SHA-images.yml"
release_draft="$(mktemp "$VPS_DEPLOY_PATH/releases/.images-XXXXXXXX.partial")"
cleanup_release_override() { rm -f -- "$release_draft"; }
trap cleanup_release_override EXIT
# Persist this credential-free override: Docker's Compose config_files label must
# keep pointing at a real file after this process exits, including manual recovery.
cat > "$release_draft" <<YAML
services:
  backend:
    image: "$API_IMAGE"
    environment:
      GIT_SHA: "$API_GIT_SHA"
    labels:
      me.vemoi.release-revision: "$RELEASE_GIT_SHA"
  ticket-issuance-worker:
    image: "$TICKET_ISSUANCE_WORKER_IMAGE"
    environment:
      GIT_SHA: "$WORKER_GIT_SHA"
    labels:
      me.vemoi.release-revision: "$RELEASE_GIT_SHA"
  frontend:
    image: "$FRONTEND_IMAGE"
    environment:
      GIT_SHA: "$FRONTEND_GIT_SHA"
    labels:
      me.vemoi.release-revision: "$RELEASE_GIT_SHA"
  qr-key-init:
    image: "$QR_KEY_INIT_IMAGE"
    environment:
      GIT_SHA: "$QR_KEY_INIT_GIT_SHA"
YAML
mv "$release_draft" "$release_override"

dc() {
  # Retain the existing project's persistent keys/media/broker volumes.
  docker compose --env-file .env.vps -p ticketing-platform \
    -f docker-compose.yml -f docker-compose.vps.yml \
    -f docker-compose.vps.external-db.yml -f "$release_override" "$@"
}

dc_backend_maintenance() {
  # One-off backend containers need a dynamic IP alongside the live API.
  # Never use this override for runtime up or enable --use-aliases on a run.
  dc -f docker-compose.vps.maintenance.yml "$@"
}

echo "Validating external PostgreSQL VPS configuration release $RELEASE_GIT_SHA"
# Never print rendered configuration: it contains production credentials.
dc config -q
dc_backend_maintenance config -q
dc pull backend ticket-issuance-worker frontend qr-key-init \
  data-protection-keys-init auth-certificate-store-init redis rabbitmq db-backup
# Pull the optional Seq image only under the explicit pilot gate above. In the
# default production deployment COMPOSE_PROFILES remains empty and Seq is not
# pulled, validated as a required service, or started.
if [[ "$SEQ_DEPLOY_ENABLED" == true ]]; then
  dc pull seq
  # Start Seq before the application services are recreated so the backend sink
  # has its ingestion endpoint available. Seq has no dependable healthcheck in
  # the pinned image yet, so do not use --wait here; only confirm Compose has
  # created the container. Backend startup must not depend on Seq availability.
  dc up -d --no-build seq
  test -n "$(dc ps -q seq)"
fi

# Validate the pulled immutable image metadata before overriding any container env.
# This rejects a mismatched manifest instead of hiding it behind the new release SHA.
for component in api worker frontend qr-key-init; do
  case "$component" in
    api) image="$API_IMAGE"; expected_sha="$API_GIT_SHA" ;;
    worker) image="$TICKET_ISSUANCE_WORKER_IMAGE"; expected_sha="$WORKER_GIT_SHA" ;;
    frontend) image="$FRONTEND_IMAGE"; expected_sha="$FRONTEND_GIT_SHA" ;;
    qr-key-init) image="$QR_KEY_INIT_IMAGE"; expected_sha="$QR_KEY_INIT_GIT_SHA" ;;
  esac
  test "$(docker image inspect --format='{{index .Config.Labels "org.opencontainers.image.revision"}}' "$image")" = "$expected_sha"
  docker image inspect --format='{{range .Config.Env}}{{println .}}{{end}}' "$image" | grep -Fx "GIT_SHA=$expected_sha" >/dev/null
done

# Check the PFX as the actual application user before stopping a running release.
dc_backend_maintenance run --rm --no-deps --pull never -T --interactive=false --entrypoint /bin/sh backend -ec \
  'test -s /run/auth-secrets/openiddict-signing.pfx && test -r /run/auth-secrets/openiddict-signing.pfx || { echo "OpenIddict PFX is missing or unreadable by the application user." >&2; exit 1; }'

# This is a single-replica deployment with a maintenance window for backup/migrate.
# A failed backup/migration must leave the job red; do not auto-rollback a schema.
dc stop backend ticket-issuance-worker
mkdir -p "$VPS_DEPLOY_PATH/backups"
chmod 700 "$VPS_DEPLOY_PATH/backups"
backup_partial="$(mktemp --suffix=.dump.partial "$VPS_DEPLOY_PATH/backups/ticketing-before-$RELEASE_GIT_SHA-XXXXXXXX")"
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
# Config-only releases must re-read container environment and bind-mounted config.
dc up -d --no-build --force-recreate backend ticket-issuance-worker frontend

for service in backend ticket-issuance-worker frontend; do
  case "$service" in
    backend) expected_image="$API_IMAGE"; expected_sha="$API_GIT_SHA" ;;
    ticket-issuance-worker) expected_image="$TICKET_ISSUANCE_WORKER_IMAGE"; expected_sha="$WORKER_GIT_SHA" ;;
    frontend) expected_image="$FRONTEND_IMAGE"; expected_sha="$FRONTEND_GIT_SHA" ;;
  esac
  container_id="$(dc ps -q "$service")"
  test -n "$container_id"
  test "$(docker inspect --format='{{.Config.Image}}' "$container_id")" = "$expected_image"
  image_sha="$(docker inspect --format='{{index .Config.Labels "org.opencontainers.image.revision"}}' "$container_id")"
  test "$image_sha" = "$expected_sha"
  test "$(docker inspect --format='{{index .Config.Labels "me.vemoi.release-revision"}}' "$container_id")" = "$RELEASE_GIT_SHA"
  docker inspect --format='{{range .Config.Env}}{{println .}}{{end}}' "$container_id" | grep -Fx "GIT_SHA=$expected_sha" >/dev/null
  echo "$service: source $image_sha; config release $RELEASE_GIT_SHA"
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
grep -Eq "\"gitSha\"[[:space:]]*:[[:space:]]*\"$API_GIT_SHA\"" <<< "$version"
curl "${curl_args[@]}" "$smoke_url/health/live" >/dev/null
curl "${curl_args[@]}" "$smoke_url/health/ready" >/dev/null
# Read the whole response before grep, avoiding a curl SIGPIPE with pipefail.
frontend_html="$(curl "${curl_args[@]}" "$smoke_url/")"
grep -q '<div id="root"></div>' <<< "$frontend_html"
echo "Production smoke passed for release $RELEASE_GIT_SHA using API source $API_GIT_SHA ($API_IMAGE)"

# Retention: keep images for the current release and immediate previous
# release, delete only images referenced by older release overrides. The
# override files themselves are retained for audit/recovery. This runs only
# after smoke has passed; a failed deployment must not prune anything.
prune_old_release_images() {
  local releases_dir="$VPS_DEPLOY_PATH/releases"
  local -a release_files=()
  local release_file=""
  local index=0
  local image=""
  local removed=0
  local failed=0

  shopt -s nullglob
  # Newest first. The current release override was just (re)written above, so
  # it is normally the newest file; the next newest is the rollback target.
  while IFS= read -r -d '' release_file; do
    release_files+=("$release_file")
  done < <(find "$releases_dir" -maxdepth 1 -type f -name '*-images.yml' -printf '%T@ %p\0' \
    | sort -z -nr | cut -z -d' ' -f2-)
  shopt -u nullglob

  if (( ${#release_files[@]} <= 2 )); then
    echo "Release image retention: ${#release_files[@]} release(s) present; nothing to prune."
    return 0
  fi

  echo "Release image retention: keeping current + previous release, pruning ${#release_files[@]} total release file(s)."

  local -A keep_images=()
  local -A seen_images=()
  for ((index = 0; index < 2; index++)); do
    while IFS= read -r image; do
      [[ -n "$image" ]] || continue
      keep_images["$image"]=1
    done < <(grep -E '^[[:space:]]*image:' "${release_files[$index]}" \
      | sed -E 's/^[[:space:]]*image:[[:space:]]*"?([^" ]+)"?.*/\1/' || true)
  done

  for ((index = 2; index < ${#release_files[@]}; index++)); do
    while IFS= read -r image; do
      [[ -n "$image" ]] || continue
      # Never remove an image still referenced by current/previous release.
      [[ -z "${keep_images[$image]:-}" ]] || continue
      # Release overrides can reuse the same digest for several components.
      [[ -z "${seen_images[$image]:-}" ]] || continue
      seen_images["$image"]=1
      echo "Release image retention: removing old release image $image"
      if docker image rm "$image" >/dev/null 2>&1; then
        removed=$((removed + 1))
      else
        failed=$((failed + 1))
      fi
    done < <(grep -E '^[[:space:]]*image:' "${release_files[$index]}" \
      | sed -E 's/^[[:space:]]*image:[[:space:]]*"?([^" ]+)"?.*/\1/' || true)
  done

  echo "Release image retention: removed $removed old image(s), $failed already absent/in-use."
  docker system df || true
}

prune_old_release_images
