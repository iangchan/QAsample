#!/usr/bin/env bash
# Run the .NET SDK from a container, for machines without a local SDK install.
# Usage: scripts/dotnet.sh build
#        scripts/dotnet.sh test
# Uses podman if available, otherwise docker. The NuGet cache lives in a named
# volume so packages are only downloaded once.
set -euo pipefail

SDK_IMAGE="${SDK_IMAGE:-mcr.microsoft.com/dotnet/sdk:10.0}"
REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

if command -v podman >/dev/null 2>&1; then
  ENGINE=podman
elif command -v docker >/dev/null 2>&1; then
  ENGINE=docker
else
  echo "Neither podman nor docker is installed." >&2
  exit 1
fi

TTY_FLAGS=()
if [ -t 0 ] && [ -t 1 ]; then
  TTY_FLAGS=(-it)
fi

COMMAND=(dotnet "$@")
if [ "${1:-}" = "ef" ]; then
  # Local tools (dotnet-ef) must be restored in each fresh container.
  COMMAND=(sh -c 'dotnet tool restore >/dev/null && exec dotnet "$@"' sh "$@")
fi

exec "$ENGINE" run --rm "${TTY_FLAGS[@]}" \
  --memory "${DOTNET_CONTAINER_MEMORY:-3g}" \
  -v "$REPO_ROOT":/src:Z \
  -v contractdemo-nuget:/root/.nuget/packages \
  -w /src \
  -e DOTNET_CLI_TELEMETRY_OPTOUT=1 \
  -e DOTNET_NOLOGO=1 \
  "$SDK_IMAGE" "${COMMAND[@]}"
