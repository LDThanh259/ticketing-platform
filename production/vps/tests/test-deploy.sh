#!/usr/bin/env bash
# Run from any directory: bash production/vps/tests/test-deploy.sh
# Uses only Bash/coreutils/flock; no Docker daemon, VPS or credentials are needed.
set -Eeuo pipefail

test_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
deploy_script="$(cd -- "$test_dir/.." && pwd -P)/deploy.sh"
temp_parent="$(cd -- "${TMPDIR:-/tmp}" && pwd -P)"
test_root="$(mktemp -d "$temp_parent/ticketing-deploy-tests.XXXXXXXX")"
cleanup() {
  # Restrict recursive cleanup to the unique test directory created above.
  if [[ "$test_root" = "$temp_parent"/ticketing-deploy-tests.* && -d "$test_root" ]]; then
    rm -rf -- "$test_root"
  fi
}
trap cleanup EXIT
mkdir "$test_root/bin"

cat > "$test_root/bin/docker" <<'MOCK'
#!/usr/bin/env bash
set -euo pipefail
printf 'docker %s\n' "$*" >> "$TEST_COMMAND_LOG"
[[ "$ASPNETCORE_ENVIRONMENT" = Production && "$DEPLOYMENT_TIER" = production \
  && "$MIGRATIONS_APPLY_ON_STARTUP" = false ]] || exit 89
image_inspection=false
if [[ "$1" = image && "$2" = inspect ]]; then
  image_inspection=true
  shift
fi
if [[ "$1" = inspect ]]; then
  format="$2"
  service="${3#container-}"
  if [[ "$image_inspection" = true ]]; then
    case "$3" in
      "$API_IMAGE") service=backend ;;
      "$TICKET_ISSUANCE_WORKER_IMAGE") service=ticket-issuance-worker ;;
      "$FRONTEND_IMAGE") service=frontend ;;
      "$QR_KEY_INIT_IMAGE") service=qr-key-init ;;
      *) exit 91 ;;
    esac
  fi
  case "$service" in
    backend) component_sha="$API_GIT_SHA" ;;
    ticket-issuance-worker) component_sha="$WORKER_GIT_SHA" ;;
    frontend) component_sha="$FRONTEND_GIT_SHA" ;;
    qr-key-init) component_sha="$QR_KEY_INIT_GIT_SHA" ;;
    *) exit 91 ;;
  esac
  case "$format" in
    *Config.Image*)
      case "$service" in
        backend) image="$API_IMAGE" ;;
        ticket-issuance-worker) image="$TICKET_ISSUANCE_WORKER_IMAGE" ;;
        frontend) image="$FRONTEND_IMAGE" ;;
        *) exit 91 ;;
      esac
      if [[ "$TEST_SCENARIO" = wrong-digest && "$service" = ticket-issuance-worker ]]; then
        image="ghcr.io/example/wrong@sha256:$(printf '%064d' 0)"
      fi
      printf '%s\n' "$image"
      ;;
    *me.vemoi.release-revision*) printf '%s\n' "$RELEASE_GIT_SHA" ;;
    *Config.Labels*)
      if [[ "$TEST_SCENARIO" = wrong-sha && "$service" = frontend ]]; then
        printf '%040d\n' 0
      else
        printf '%s\n' "$component_sha"
      fi
      ;;
    *Config.Env*)
      if [[ "$TEST_SCENARIO" = wrong-baked-sha && "$service" = backend ]]; then
        printf 'GIT_SHA=%040d\n' 0
      else
        printf 'GIT_SHA=%s\n' "$component_sha"
      fi
      ;;
    *State.Health*) printf 'healthy\n' ;;
    *) exit 92 ;;
  esac
  exit
fi

if [[ "$1" = image && "$2" = rm ]]; then
  shift 2
  [[ "$*" != *latest* && "$*" != *postgres* ]] || exit 98
  printf 'removed %s\n' "$*"
  exit 0
fi
if [[ "$1" = system && "$2" = df ]]; then
  printf 'TYPE TOTAL SIZE\nImages 8 2.615GB\n'
  exit 0
fi

[[ "$1" = compose ]] || exit 93
shift
# Every operation must retain one env file, project and the external DB override.
expected=(--env-file .env.vps -p ticketing-platform -f docker-compose.yml
  -f docker-compose.vps.yml -f docker-compose.vps.external-db.yml)
for argument in "${expected[@]}"; do
  [[ "${1:-}" = "$argument" ]] || exit 94
  shift
done
# The generated release override is required even for a config-only release.
[[ "${1:-}" = -f && "${2:-}" = "$VPS_DEPLOY_PATH/releases/$RELEASE_GIT_SHA-images.yml" ]] || exit 94
release_override="$2"
[[ -s "$release_override" ]] || exit 94
grep -F "GIT_SHA: \"$API_GIT_SHA\"" "$release_override" >/dev/null || exit 94
grep -F "GIT_SHA: \"$WORKER_GIT_SHA\"" "$release_override" >/dev/null || exit 94
grep -F "GIT_SHA: \"$FRONTEND_GIT_SHA\"" "$release_override" >/dev/null || exit 94
grep -F "me.vemoi.release-revision: \"$RELEASE_GIT_SHA\"" "$release_override" >/dev/null || exit 94
shift 2
maintenance_override=false
if [[ "${1:-}" = -f ]]; then
  [[ "${2:-}" = docker-compose.vps.maintenance.yml ]] || exit 94
  maintenance_override=true
  shift 2
fi
command="$1"
shift
case "$command" in
  config)
    if [[ "$maintenance_override" = true ]]; then
      [[ "$*" = -q ]] || exit 94
      [[ -f docker-compose.vps.maintenance.yml ]] || exit 21
    fi
    ;;
  pull|stop)
    [[ "$maintenance_override" = false ]] || exit 94
    if [[ "$command" = stop ]]; then
      rm -f -- "$TEST_RUNTIME_ACTIVE_FILE"
    fi
    ;;
  run)
    # Compose run supports --pull/--build, but not up's --no-build option.
    for argument in "$@"; do
      [[ "$argument" != --no-build ]] || exit 90
    done
    arguments=" $* "
    if [[ "$arguments" = *' db-backup '* ]]; then
      [[ "$maintenance_override" = false ]] || exit 94
      if [[ "$arguments" = *' pg_restore '* ]]; then
        if [[ "$TEST_SCENARIO" = invalid-backup ]]; then exit 19; fi
        while [[ "$1" != --volume ]]; do shift; done
        backup_path="${2%:/backup.dump:ro}"
        [[ -s "$backup_path" ]] || exit 95
      else
        # Reproduce the backup client's tendency to drain inherited stdin.
        # A file-based deploy with stdin closed must still reach migration/smoke.
        stdin_bytes="$(wc -c)"
        printf 'backup-stdin-bytes=%s\n' "$stdin_bytes" >> "$TEST_COMMAND_LOG"
        [[ "$TEST_SCENARIO" != backup-failure ]] || exit 17
        printf 'PGDMP-fake-regression-fixture\n'
      fi
    else
      [[ "$arguments" = *' backend '* ]] || exit 96
      # A running release already owns the backend's fixed address. A one-off
      # maintenance container must clear it, even before the release is stopped.
      if [[ "$maintenance_override" = false && -f "$TEST_RUNTIME_ACTIVE_FILE" ]]; then
        printf 'backend static IP is already in use\n' >&2
        exit 23
      fi
      [[ "$maintenance_override" = true ]] || exit 94
      if [[ "$arguments" = *' --migrate '* ]]; then
        [[ "$TEST_SCENARIO" != migration-failure ]] || exit 18
      elif [[ "$arguments" = *' --entrypoint /bin/sh backend '* ]]; then
        [[ "$TEST_SCENARIO" != missing-pfx ]] || exit 20
      else
        exit 96
      fi
    fi
    ;;
  up) [[ "$maintenance_override" = false ]] || exit 94 ;;
  ps)
    [[ "$maintenance_override" = false ]] || exit 94
    printf 'container-%s\n' "${@: -1}"
    ;;
  exec)
    [[ "$maintenance_override" = false ]] || exit 94
    printf 'https://www.vemoi.me\n'
    ;;
  port)
    [[ "$maintenance_override" = false ]] || exit 94
    printf '127.0.0.1:3000\n'
    ;;
  *) exit 97 ;;
esac
MOCK

cat > "$test_root/bin/curl" <<'MOCK'
#!/usr/bin/env bash
set -euo pipefail
url="${@: -1}"
printf 'curl %s\n' "$url" >> "$TEST_COMMAND_LOG"
[[ "$url" = http://127.0.0.1:3000/* ]] || exit 98
case "$url" in
  */health/version)
    if [[ "$TEST_SCENARIO" = caddy-placeholder ]]; then
      printf 'Vemoi HTTPS ready'
    else
      if [[ "$TEST_SCENARIO" = release-sha-spoof ]]; then
        printf '{"gitSha":"%s"}\n' "$RELEASE_GIT_SHA"
      else
        printf '{"gitSha":"%s"}\n' "$API_GIT_SHA"
      fi
    fi
    ;;
  */health/ready)
    [[ "$TEST_SCENARIO" != readiness-failure ]] || exit 22
    printf '{"status":"Healthy"}\n'
    ;;
  */health/live) printf '{"status":"Healthy"}\n' ;;
  */) printf '<!doctype html><div id="root"></div>\n' ;;
  *) exit 99 ;;
esac
MOCK
chmod +x "$test_root/bin/docker" "$test_root/bin/curl"

export PATH="$test_root/bin:$PATH"
export RELEASE_GIT_SHA=1234567890abcdef1234567890abcdef12345678
export API_GIT_SHA=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa
export WORKER_GIT_SHA=bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb
export FRONTEND_GIT_SHA=cccccccccccccccccccccccccccccccccccccccc
export QR_KEY_INIT_GIT_SHA=dddddddddddddddddddddddddddddddddddddddd
# Even a hostile caller cannot change the production deployment mode.
export ASPNETCORE_ENVIRONMENT=Development DEPLOYMENT_TIER=development
digest=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa
export API_IMAGE="ghcr.io/example/ticketing/backend@sha256:$digest"
export TICKET_ISSUANCE_WORKER_IMAGE="ghcr.io/example/ticketing/worker@sha256:$digest"
export FRONTEND_IMAGE="ghcr.io/example/ticketing/frontend@sha256:$digest"
export QR_KEY_INIT_IMAGE="ghcr.io/example/ticketing/qr-key-init@sha256:$digest"

fail() { printf 'FAIL: %s\n' "$*" >&2; exit 1; }
assert_contains() { grep -F -- "$2" "$1" >/dev/null || fail "Expected '$2' in $1"; }
assert_absent() { if grep -F -- "$2" "$1" >/dev/null; then fail "Unexpected '$2' in $1"; fi; }
assert_before() {
  local first_line second_line
  first_line="$(grep -n -F -- "$2" "$1" | head -n 1 | cut -d: -f1)"
  second_line="$(grep -n -F -- "$3" "$1" | head -n 1 | cut -d: -f1)"
  [[ -n "$first_line" && -n "$second_line" && "$first_line" -lt "$second_line" ]] \
    || fail "Expected '$2' before '$3' in $1"
}

run_case() {
  export TEST_SCENARIO="$1"
  expected_status="$2"
  export VPS_DEPLOY_PATH="$test_root/$TEST_SCENARIO"
  export TEST_COMMAND_LOG="$VPS_DEPLOY_PATH/commands.log"
  export TEST_RUNTIME_ACTIVE_FILE="$VPS_DEPLOY_PATH/backend-active"
  mkdir -p "$VPS_DEPLOY_PATH/production"
  : > "$TEST_COMMAND_LOG"
  printf 'TEST_FIXTURE=not-a-production-secret\n' > "$VPS_DEPLOY_PATH/production/.env.vps"
  if [[ "$TEST_SCENARIO" = seq-enabled ]]; then
    printf 'SEQ_DEPLOY_ENABLED=true\nSEQ_IMAGE=datalust/seq@sha256:%064d\n' 0 >> "$VPS_DEPLOY_PATH/production/.env.vps"
  elif [[ "$TEST_SCENARIO" = seq-enabled-invalid-image ]]; then
    printf 'SEQ_DEPLOY_ENABLED=true\nSEQ_IMAGE=datalust/seq:latest\n' >> "$VPS_DEPLOY_PATH/production/.env.vps"
  fi
  if [[ "$TEST_SCENARIO" != missing-maintenance-override ]]; then
    printf 'services: {}\n' > "$VPS_DEPLOY_PATH/production/docker-compose.vps.maintenance.yml"
  fi
  if [[ "$TEST_SCENARIO" = active-backend ]]; then
    touch "$TEST_RUNTIME_ACTIVE_FILE"
  fi
  if [[ "$TEST_SCENARIO" = release-retention ]]; then
    mkdir -p "$VPS_DEPLOY_PATH/releases"
    cat > "$VPS_DEPLOY_PATH/releases/previous-images.yml" <<'YAML'
services:
  backend:
    image: "ghcr.io/example/previous-backend@sha256:1111111111111111111111111111111111111111111111111111111111111111"
  ticket-issuance-worker:
    image: "ghcr.io/example/previous-worker@sha256:2222222222222222222222222222222222222222222222222222222222222222"
YAML
    cat > "$VPS_DEPLOY_PATH/releases/old-images.yml" <<'YAML'
services:
  backend:
    image: "ghcr.io/example/old-backend@sha256:3333333333333333333333333333333333333333333333333333333333333333"
  ticket-issuance-worker:
    image: "ghcr.io/example/old-worker@sha256:4444444444444444444444444444444444444444444444444444444444444444"
  frontend:
    image: "ghcr.io/example/old-frontend@sha256:5555555555555555555555555555555555555555555555555555555555555555"
YAML
    touch -d '2 hours ago' "$VPS_DEPLOY_PATH/releases/old-images.yml"
    touch -d '1 hour ago' "$VPS_DEPLOY_PATH/releases/previous-images.yml"
  fi
  # Match the VPS's original permissive umask. The deploy must secure new backups.
  set +e
  (umask 002
   if [[ "$TEST_SCENARIO" = missing-component-sha ]]; then unset WORKER_GIT_SHA; fi
   printf 'stdin-must-not-reach-child\n' | bash "$deploy_script") > "$VPS_DEPLOY_PATH/output.log" 2>&1
  status="$?"
  set -e
  if [[ "$expected_status" = success ]]; then
    [[ "$status" = 0 ]] || { cat "$VPS_DEPLOY_PATH/output.log" >&2; fail "$1 exited $status"; }
    assert_contains "$VPS_DEPLOY_PATH/output.log" "Production smoke passed for release $RELEASE_GIT_SHA using API source $API_GIT_SHA"
  else
    [[ "$status" != 0 ]] || fail "$1 reported success"
    assert_absent "$VPS_DEPLOY_PATH/output.log" 'Production smoke passed'
  fi
  # No path may start a local DB server or the optional monitoring stack.
  assert_absent "$TEST_COMMAND_LOG" ' up -d postgres'
  assert_absent "$TEST_COMMAND_LOG" 'prometheus'
  assert_absent "$TEST_COMMAND_LOG" 'alertmanager'
}

run_case stdin-draining-child success
assert_contains "$TEST_COMMAND_LOG" 'backup-stdin-bytes=0'
assert_contains "$TEST_COMMAND_LOG" 'backend --migrate'
assert_contains "$TEST_COMMAND_LOG" 'up -d --no-build --force-recreate backend ticket-issuance-worker frontend'
assert_contains "$TEST_COMMAND_LOG" 'curl http://127.0.0.1:3000/health/ready'
backup_files=("$VPS_DEPLOY_PATH"/backups/*.dump)
[[ "${#backup_files[@]}" = 1 && -s "${backup_files[0]}" ]] || fail 'Expected one verified backup'
[[ "$(stat -c %a "${backup_files[0]}")" = 600 ]] || fail 'Backup was not created mode 600'
printf 'PASS: stdin-draining child reaches migration, startup and smoke; backup mode 600\n'

run_case active-backend success
assert_contains "$TEST_COMMAND_LOG" 'docker-compose.vps.maintenance.yml config -q'
assert_contains "$TEST_COMMAND_LOG" 'docker-compose.vps.maintenance.yml run --rm --no-deps'
assert_contains "$TEST_COMMAND_LOG" 'backend --migrate'
assert_before "$TEST_COMMAND_LOG" 'docker-compose.vps.maintenance.yml config -q' ' stop '
assert_before "$TEST_COMMAND_LOG" '--entrypoint /bin/sh backend' ' stop '
[[ ! -f "$TEST_RUNTIME_ACTIVE_FILE" ]] || fail 'Active backend was not stopped'
printf 'PASS: active backend permits maintenance preflight without a static IP collision\n'

run_case missing-maintenance-override failure
assert_contains "$TEST_COMMAND_LOG" 'docker-compose.vps.maintenance.yml config -q'
assert_absent "$TEST_COMMAND_LOG" ' stop '
assert_absent "$TEST_COMMAND_LOG" 'backend --migrate'
printf 'PASS: missing maintenance override fails before downtime\n'

run_case missing-pfx failure
assert_absent "$TEST_COMMAND_LOG" ' stop '
assert_absent "$TEST_COMMAND_LOG" 'backend --migrate'
printf 'PASS: missing PFX fails before downtime\n'

run_case backup-failure failure
assert_absent "$TEST_COMMAND_LOG" 'backend --migrate'
assert_absent "$TEST_COMMAND_LOG" 'up -d --no-build --force-recreate backend ticket-issuance-worker frontend'
printf 'PASS: backup failure blocks migration and runtime startup\n'

run_case invalid-backup failure
assert_absent "$TEST_COMMAND_LOG" 'backend --migrate'
printf 'PASS: invalid backup blocks migration\n'

run_case migration-failure failure
assert_contains "$TEST_COMMAND_LOG" 'backend --migrate'
assert_absent "$TEST_COMMAND_LOG" 'up -d --no-build --force-recreate backend ticket-issuance-worker frontend'
printf 'PASS: migration failure blocks runtime startup\n'

run_case wrong-digest failure
assert_absent "$TEST_COMMAND_LOG" 'curl '
printf 'PASS: wrong runtime image digest fails before smoke\n'

run_case wrong-sha failure
assert_absent "$TEST_COMMAND_LOG" 'curl '
printf 'PASS: wrong runtime revision fails before smoke\n'

run_case caddy-placeholder failure
assert_contains "$TEST_COMMAND_LOG" 'curl http://127.0.0.1:3000/health/version'
assert_absent "$TEST_COMMAND_LOG" 'curl http://127.0.0.1:3000/health/ready'
printf 'PASS: placeholder HTTP 200 cannot satisfy release version check\n'

run_case readiness-failure failure
assert_contains "$TEST_COMMAND_LOG" 'curl http://127.0.0.1:3000/health/ready'
printf 'PASS: failed API readiness prevents successful deployment\n'

run_case wrong-baked-sha failure
assert_absent "$TEST_COMMAND_LOG" ' stop '
printf 'PASS: inconsistent baked image SHA fails before downtime\n'

run_case missing-component-sha failure
assert_absent "$TEST_COMMAND_LOG" 'docker '
printf 'PASS: absent component revision metadata fails closed\n'

run_case release-sha-spoof failure
assert_contains "$TEST_COMMAND_LOG" 'curl http://127.0.0.1:3000/health/version'
printf 'PASS: release SHA cannot masquerade as the reused API source SHA\n'

run_case config-only-reuse success
assert_contains "$TEST_COMMAND_LOG" 'up -d --no-build --force-recreate backend ticket-issuance-worker frontend'
assert_contains "$VPS_DEPLOY_PATH/output.log" "backend: source $API_GIT_SHA; config release $RELEASE_GIT_SHA"
assert_absent "$TEST_COMMAND_LOG" ' build '
[[ -s "$VPS_DEPLOY_PATH/releases/$RELEASE_GIT_SHA-images.yml" ]] || fail 'Persistent release override is missing'
if compgen -G "$VPS_DEPLOY_PATH/releases/*.partial" >/dev/null; then fail 'Temporary release draft was not cleaned'; fi
printf 'PASS: config-only deploy recreates services while retaining distinct source SHAs\n'

run_case seq-enabled success
assert_contains "$TEST_COMMAND_LOG" 'pull seq'
assert_contains "$TEST_COMMAND_LOG" 'up -d --no-build seq'
assert_before "$TEST_COMMAND_LOG" 'up -d --no-build seq' ' stop '
assert_absent "$TEST_COMMAND_LOG" 'up -d postgres'
printf 'PASS: Seq pilot gate pulls and starts Seq before application downtime\n'

run_case seq-enabled-invalid-image failure
assert_absent "$TEST_COMMAND_LOG" 'docker '
assert_absent "$TEST_COMMAND_LOG" ' stop '
printf 'PASS: Seq pilot gate rejects a mutable Seq image before any Docker command\n'

run_case release-retention success
assert_contains "$TEST_COMMAND_LOG" 'docker image rm ghcr.io/example/old-backend@sha256:3333333333333333333333333333333333333333333333333333333333333333'
assert_contains "$TEST_COMMAND_LOG" 'docker image rm ghcr.io/example/old-worker@sha256:4444444444444444444444444444444444444444444444444444444444444444'
assert_contains "$TEST_COMMAND_LOG" 'docker image rm ghcr.io/example/old-frontend@sha256:5555555555555555555555555555555555555555555555555555555555555555'
assert_absent "$TEST_COMMAND_LOG" 'docker image rm ghcr.io/example/previous-backend@sha256:1111111111111111111111111111111111111111111111111111111111111111'
assert_absent "$TEST_COMMAND_LOG" 'docker image rm ghcr.io/example/previous-worker@sha256:2222222222222222222222222222222222222222222222222222222222222222'
assert_absent "$TEST_COMMAND_LOG" "docker image rm $API_IMAGE"
assert_absent "$TEST_COMMAND_LOG" "docker image rm $TICKET_ISSUANCE_WORKER_IMAGE"
assert_contains "$VPS_DEPLOY_PATH/output.log" 'Release image retention: removed 3 old image(s)'
assert_before "$TEST_COMMAND_LOG" 'curl http://127.0.0.1:3000/health/ready' 'docker image rm ghcr.io/example/old-backend@sha256:3333333333333333333333333333333333333333333333333333333333333333'
printf 'PASS: release retention keeps current and previous release images, prunes older releases after smoke\n'

printf 'All 18 VPS deploy regression scenarios passed.\n'
