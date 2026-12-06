#!/usr/bin/env bash
# Run from any directory with a Docker daemon and Compose >= 2.24.4.
# Uses only isolated Alpine fixtures; no production configuration or credentials.
set -Eeuo pipefail

test_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
maintenance_override="$(cd -- "$test_dir/../.." && pwd -P)/docker-compose.vps.maintenance.yml"
temp_parent="$(cd -- "${TMPDIR:-/tmp}" && pwd -P)"
test_root="$(mktemp -d "$temp_parent/ticketing-maintenance-network.XXXXXXXX")"
project="ticketing-maintenance-$BASHPID-$RANDOM"
proxy_network="$project-proxy"
fixture="$test_root/compose.yml"
collision="$project-collision"
preflight="$project-preflight"
migrator="$project-migrator"
observer="$project-observer"
initializer="$project-initializer"
fixture_volume="$project-pfx"
network_created=false
volume_created=false
runtime_id=''

dc() {
  docker compose --env-file /dev/null --project-directory "$test_root" \
    -p "$project" -f "$fixture" "$@"
}
dcm() {
  dc -f "$maintenance_override" "$@"
}
fail() { printf 'FAIL: %s\n' "$*" >&2; exit 1; }
assert_equal() { [[ "$1" = "$2" ]] || fail "$3: expected '$1', got '$2'"; }
container_ip() {
  docker inspect --format "{{with index .NetworkSettings.Networks \"$proxy_network\"}}{{.IPAddress}}{{end}}" "$1"
}
assert_runtime() {
  assert_equal true "$(docker inspect --format '{{.State.Running}}' "$runtime_id")" 'Original runtime remains running'
  assert_equal "$static_ip" "$(container_ip "$runtime_id")" 'Original runtime keeps its static address'
}
cleanup() {
  status=$?
  trap - EXIT
  set +e
  # Every name below belongs to this unique test project, including failed runs
  # that Docker may retain when networking fails before --rm can take effect.
  docker rm -f "$collision" "$preflight" "$migrator" "$observer" "$initializer" >/dev/null 2>&1
  if [[ -s "$fixture" ]]; then
    dc down --timeout 1 --remove-orphans >/dev/null 2>&1
  fi
  if [[ -n "$runtime_id" ]]; then docker rm -f "$runtime_id" >/dev/null 2>&1; fi
  if [[ "$volume_created" = true ]]; then
    owner="$(docker volume inspect --format '{{index .Labels "ticketing.maintenance-network-test"}}' "$fixture_volume" 2>/dev/null)"
    if [[ "$owner" = "$project" ]]; then
      if ! docker volume rm "$fixture_volume" >/dev/null 2>&1; then
        printf 'FAIL: could not remove owned test volume %s\n' "$fixture_volume" >&2
        status=1
      fi
    fi
  fi
  if [[ "$network_created" = true ]]; then
    owner="$(docker network inspect --format '{{index .Labels "ticketing.maintenance-network-test"}}' "$proxy_network" 2>/dev/null)"
    if [[ "$owner" = "$project" ]]; then
      if ! docker network rm "$proxy_network" >/dev/null 2>&1; then
        printf 'FAIL: could not remove owned test network %s\n' "$proxy_network" >&2
        status=1
      fi
    fi
  fi
  # Bound filesystem cleanup to the unique temporary directory created above.
  if [[ "$test_root" = "$temp_parent"/ticketing-maintenance-network.* && -d "$test_root" ]]; then
    rm -rf -- "$test_root"
  fi
  exit "$status"
}
trap cleanup EXIT

# Let Docker allocate an unused subnet instead of assuming a private range is free.
docker network create --label "ticketing.maintenance-network-test=$project" "$proxy_network" >/dev/null
network_created=true
read -r subnet gateway <<< "$(docker network inspect --format '{{with index .IPAM.Config 0}}{{.Subnet}} {{.Gateway}}{{end}}' "$proxy_network")"
ipv4_number() {
  local octets octet value=0
  IFS=. read -r -a octets <<< "$1"
  [[ "${#octets[@]}" = 4 ]] || fail 'Docker did not allocate an IPv4 network'
  for octet in "${octets[@]}"; do
    [[ "$octet" =~ ^[0-9]{1,3}$ ]] && (( 10#$octet <= 255 )) || fail 'Invalid Docker IPv4 address'
    value=$((value * 256 + 10#$octet))
  done
  printf '%s\n' "$value"
}
prefix="${subnet#*/}"
[[ "$prefix" =~ ^[0-9]+$ ]] && (( prefix >= 1 && prefix <= 29 )) || fail 'Test network needs at least eight IPv4 addresses'
network_number="$(ipv4_number "${subnet%/*}")"
gateway_number="$(ipv4_number "$gateway")"
mask=$(((0xffffffff << (32 - prefix)) & 0xffffffff))
broadcast=$(((network_number & mask) | (0xffffffff ^ mask)))
static_number=$((gateway_number + 2))
(( gateway_number > (network_number & mask) && static_number < broadcast )) || fail 'Cannot reserve an address after the Docker gateway'
printf -v static_ip '%d.%d.%d.%d' "$(((static_number >> 24) & 255))" "$(((static_number >> 16) & 255))" "$(((static_number >> 8) & 255))" "$((static_number & 255))"

export MAINTENANCE_TEST_NETWORK="$proxy_network" MAINTENANCE_TEST_STATIC_IP="$static_ip"
export MAINTENANCE_TEST_VOLUME="$fixture_volume"
export COMPOSE_PROFILES=
cat > "$fixture" <<'YAML'
services:
  backend:
    image: alpine:3.23
    user: "1654:1654"
    command: ["sh", "-ec", "exec sleep 300"]
    volumes:
      - fixture-pfx:/run/auth-secrets:ro
    networks:
      default: {}
      admission-proxy:
        ipv4_address: ${MAINTENANCE_TEST_STATIC_IP}
        aliases: [admission-api-proxy]
networks:
  default: {}
  admission-proxy:
    external: true
    name: ${MAINTENANCE_TEST_NETWORK}
volumes:
  fixture-pfx:
    external: true
    name: ${MAINTENANCE_TEST_VOLUME}
YAML
dc pull --quiet backend
docker volume create --label "ticketing.maintenance-network-test=$project" "$fixture_volume" >/dev/null
volume_created=true
docker run --rm --pull never --name "$initializer" --volume "$fixture_volume:/run/auth-secrets" \
  alpine:3.23 sh -ec \
  'printf "isolated-readable-certificate-fixture\n" > /run/auth-secrets/openiddict-signing.pfx; chmod 644 /run/auth-secrets/openiddict-signing.pfx'
dc up -d --no-build --pull never backend
runtime_id="$(dc ps -q backend)"
[[ -n "$runtime_id" ]] || fail 'Runtime fixture did not start'
assert_runtime

# Reproduce the original failure while the existing runtime is still serving.
if dc run --rm --no-deps --pull never -T --interactive=false --name "$collision" \
    backend true > "$test_root/collision.log" 2>&1; then
  fail 'Unmodified one-off command unexpectedly reused the occupied static IP'
fi
grep -qi 'address already in use' "$test_root/collision.log" || {
  cat "$test_root/collision.log" >&2
  fail 'Unmodified one-off command did not fail for the expected IP collision'
}
docker rm -f "$collision" >/dev/null 2>&1 || true
assert_runtime
printf 'PASS: ordinary compose run reproduces the occupied static IP failure\n'

# Keep the successful PFX preflight alive long enough to inspect its networking.
dcm run --rm --no-deps --pull never -d -T --interactive=false --name "$preflight" \
  --entrypoint /bin/sh backend -ec \
  'test -s /run/auth-secrets/openiddict-signing.pfx && test -r /run/auth-secrets/openiddict-signing.pfx && exec sleep 300' >/dev/null
assert_equal true "$(docker inspect --format '{{.State.Running}}' "$preflight")" 'Maintenance preflight is running'
preflight_ip="$(container_ip "$preflight")"
[[ -n "$preflight_ip" && "$preflight_ip" != "$static_ip" ]] || fail 'Maintenance preflight did not receive a separate dynamic IP'
assert_equal 2 "$(docker inspect --format '{{len .NetworkSettings.Networks}}' "$preflight")" 'Maintenance preserves both service networks'
assert_runtime

# A one-off run must not join the runtime's backend/admission-api-proxy DNS aliases.
docker run --rm --pull never --interactive --name "$observer" --network "$proxy_network" \
  alpine:3.23 sh -s -- "$static_ip" <<'SH'
set -eu
for hostname in backend admission-api-proxy; do
  addresses="$(nslookup -type=A "$hostname" 127.0.0.11 | awk '$1 == "Name:" { answer = 1; next } answer && $1 == "Address:" { print $2 }' | sort -u)"
  if [ "$addresses" != "$1" ]; then
    printf 'Unexpected DNS addresses for %s: %s\n' "$hostname" "$addresses" >&2
    exit 1
  fi
done
SH
docker rm -f "$preflight" >/dev/null
assert_runtime
printf 'PASS: maintenance preflight uses a dynamic IP and preserves runtime DNS/IP\n'

# Match deployment: stop the old API, run a one-off migrator, start normal runtime.
dc stop --timeout 1 backend
dcm run --rm --no-deps --pull never -T --interactive=false --name "$migrator" \
  --entrypoint /bin/sh backend -ec \
  'test -s /run/auth-secrets/openiddict-signing.pfx && test -r /run/auth-secrets/openiddict-signing.pfx && printf "maintenance-migration-ok\n"' \
  > "$test_root/migration.log"
grep -Fx 'maintenance-migration-ok' "$test_root/migration.log" >/dev/null || fail 'Migration-style one-off command failed'
dc up -d --no-build --pull never backend
runtime_id="$(dc ps -q backend)"
assert_runtime
printf 'PASS: migration-style command completes and normal runtime restores its static IP\n'
printf 'All maintenance network regression checks passed.\n'
