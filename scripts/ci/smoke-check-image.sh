#!/usr/bin/env bash
# Smoke check a freshly built ContractDemo image, without a database.
#
# Usage: scripts/ci/smoke-check-image.sh <image> <expected-commit-sha> <expected-version> [<expected-ci-run>]
#
# Starts the container as Production with an unreachable database, then checks:
#   - GET /health/live is 200 (OPS-01): the process starts in the distroless image
#   - GET /health/ready is 503 (OPS-02): readiness really depends on the database
#   - GET /version reports the expected commit, version and, if given, CI run number (OPS-03)
#   - every test-hook route is 404 (TH-01, TH-02)
#
# Uses docker if available, otherwise podman. All configuration values are throwaway
# placeholders: the container has no database and is removed afterwards.
set -euo pipefail

IMAGE="${1:?usage: smoke-check-image.sh <image> <commit-sha> <version>}"
EXPECTED_SHA="${2:?missing expected commit sha}"
EXPECTED_VERSION="${3:?missing expected version}"
EXPECTED_CI_RUN="${4:-}"
PORT="${SMOKE_PORT:-18080}"
NAME="contractdemo-smoke-$$"
BASE="http://127.0.0.1:${PORT}"

if command -v docker >/dev/null 2>&1; then
  ENGINE=docker
else
  ENGINE=podman
fi

failures=0
pass() { echo "PASS  $1"; }
fail() { echo "FAIL  $1"; failures=$((failures + 1)); }

cleanup() {
  if [ "$failures" -gt 0 ]; then
    echo "--- container log (last 30 lines, each cut to 400 characters) ---"
    "$ENGINE" logs "$NAME" 2>&1 | tail -n 30 | cut -c 1-400 || true
  fi
  "$ENGINE" rm -f "$NAME" >/dev/null 2>&1 || true
}
trap cleanup EXIT

"$ENGINE" run -d --name "$NAME" -p "127.0.0.1:${PORT}:8080" \
  -e ASPNETCORE_ENVIRONMENT=Production \
  -e App__EnvironmentName=ci-smoke \
  -e "ConnectionStrings__Sql=Server=127.0.0.1,1;Database=none;User Id=none;Password=none;Encrypt=True;TrustServerCertificate=True;Connect Timeout=2" \
  -e Jwt__SigningKey=ci-smoke-placeholder-signing-key-0123456789 \
  -e TestHooks__Enabled=true \
  -e TestHooks__Key=ci-smoke-placeholder \
  "$IMAGE" >/dev/null

# Wait up to 30 s for the process to answer (NFR-02 allows 30 s for a cold start).
status=""
for _ in $(seq 1 30); do
  status="$(curl -s -o /dev/null -w '%{http_code}' "$BASE/health/live" || true)"
  [ "$status" = "200" ] && break
  sleep 1
done

http_status() { curl -s -o /dev/null -w '%{http_code}' -X "$1" "$BASE$2" -H 'X-Test-Key: ci-smoke-placeholder' || true; }

if [ "$status" = "200" ]; then pass "GET /health/live is 200"; else fail "GET /health/live is 200 (got '$status')"; fi

ready="$(http_status GET /health/ready)"
if [ "$ready" = "503" ]; then pass "GET /health/ready is 503 without a database"; else fail "GET /health/ready is 503 without a database (got '$ready')"; fi

version_json="$(curl -s "$BASE/version" || true)"
echo "      /version: $version_json"
if printf '%s' "$version_json" | grep -q "\"commitSha\":\"${EXPECTED_SHA}\""; then
  pass "/version reports commit $EXPECTED_SHA"
else
  fail "/version reports commit $EXPECTED_SHA"
fi
if printf '%s' "$version_json" | grep -q "\"version\":\"${EXPECTED_VERSION}\""; then
  pass "/version reports version $EXPECTED_VERSION"
else
  fail "/version reports version $EXPECTED_VERSION"
fi
if [ -n "$EXPECTED_CI_RUN" ]; then
  if printf '%s' "$version_json" | grep -q "\"ciRunNumber\":\"${EXPECTED_CI_RUN}\""; then
    pass "/version reports CI run $EXPECTED_CI_RUN"
  else
    fail "/version reports CI run $EXPECTED_CI_RUN"
  fi
fi

# TH-01/TH-02: in Production the test hooks don't exist, even with TestHooks__Enabled=true.
for route in "POST /api/test/reset" "POST /api/test/seed" "GET /api/test/clock" "PUT /api/test/clock" "DELETE /api/test/clock" "POST /api/test/jobs/daily"; do
  code="$(http_status ${route% *} ${route#* })"
  if [ "$code" = "404" ]; then pass "$route is 404 in Production"; else fail "$route is 404 in Production (got '$code')"; fi
done

if [ "$failures" -gt 0 ]; then
  echo "$failures smoke check(s) failed"
  exit 1
fi
echo "All smoke checks passed"
