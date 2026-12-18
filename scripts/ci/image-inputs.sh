#!/usr/bin/env bash
# The image inputs (CI-07, ADR 0020): everything the Dockerfile copies, plus the Dockerfile
# and .dockerignore themselves. Keep in step with the Dockerfile's COPY lines: a missing path
# means changes to it are neither built nor counted.
#
#   scripts/ci/image-inputs.sh list          the paths, space-separated
#   scripts/ci/image-inputs.sh key [rev]     the content key of rev (default HEAD)
#
# The content key is a SHA-256 of `git ls-tree` over the inputs: the git object IDs of exactly
# what goes into the image. It changes only when they do, and is the same on every machine.
# Published images are tagged content-<key>.
set -euo pipefail

inputs=(Dockerfile .dockerignore global.json Directory.Build.props Directory.Packages.props
        .editorconfig dotnet-tools.json src)

case "${1:-}" in
  list) echo "${inputs[*]}" ;;
  key)
    rev=${2:-HEAD}
    tree=$(git ls-tree "$rev" -- "${inputs[@]}")
    [ -n "$tree" ] || { echo "No image inputs in $rev" >&2; exit 1; }
    sha256sum <<< "$tree" | cut -d' ' -f1
    ;;
  *) echo "usage: $0 list | key [rev]" >&2; exit 2 ;;
esac
