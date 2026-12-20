#!/usr/bin/env bash
# Checks that docs/openapi.json describes the API a built image serves (spec §6: the OpenAPI
# description is committed with each release). CI runs it on every image it builds, so a build
# whose API differs from the committed file fails, and so is never published or deployed.
#
#   scripts/ci/check-openapi.sh <image>            # compare; exit 1 and show the diff if different
#   scripts/ci/check-openapi.sh <image> --write    # update docs/openapi.json from the image
#
# After changing the API, build the image locally and run it with --write, e.g.
#   docker build -t contractdemo:local .
#   scripts/ci/check-openapi.sh contractdemo:local --write
#
# Starts the image as Staging (the description isn't served in Production), with no database
# and no test hooks: serving the description needs neither. The "servers" entry is removed,
# because it only reflects the address the request was sent to. Uses docker if available,
# otherwise podman. The container is removed afterwards.
set -euo pipefail

IMAGE="${1:?usage: check-openapi.sh <image> [--write]}"
MODE="${2:-check}"
PORT="${OPENAPI_PORT:-18081}"
NAME="contractdemo-openapi-$$"
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
FILE="$ROOT/docs/openapi.json"

if command -v docker > /dev/null 2>&1; then
  ENGINE=docker
else
  ENGINE=podman
fi

cleanup() { "$ENGINE" rm -f "$NAME" > /dev/null 2>&1 || true; }
trap cleanup EXIT

"$ENGINE" run -d --name "$NAME" -p "127.0.0.1:${PORT}:8080" \
  -e ASPNETCORE_ENVIRONMENT=Staging \
  -e App__EnvironmentName=ci-openapi \
  -e "ConnectionStrings__Sql=Server=127.0.0.1,1;Database=none;User Id=none;Password=none;Encrypt=True;TrustServerCertificate=True;Connect Timeout=2" \
  -e Jwt__SigningKey=ci-openapi-placeholder-signing-key-0123456789 \
  -e TestHooks__Enabled=false \
  "$IMAGE" > /dev/null

actual="$(mktemp)"
trap 'cleanup; rm -f "$actual"' EXIT
for _ in $(seq 1 30); do
  if curl -fsS "http://127.0.0.1:${PORT}/openapi/v1.json" 2> /dev/null | jq 'del(.servers)' > "$actual" 2> /dev/null; then
    break
  fi
  : > "$actual"
  sleep 1
done
if [ ! -s "$actual" ]; then
  echo "The image didn't serve /openapi/v1.json within 30 seconds."
  "$ENGINE" logs "$NAME" 2>&1 | tail -n 30 | cut -c 1-400 || true
  exit 1
fi

if [ "$MODE" = "--write" ]; then
  cp "$actual" "$FILE"
  echo "Wrote docs/openapi.json from $IMAGE."
  exit 0
fi

if diff -u --label docs/openapi.json --label "$IMAGE" "$FILE" "$actual"; then
  echo "docs/openapi.json matches the API $IMAGE serves."
else
  echo "::error::docs/openapi.json doesn't match the API this image serves. Update it with: scripts/ci/check-openapi.sh <image> --write"
  exit 1
fi
