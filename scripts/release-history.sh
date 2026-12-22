#!/usr/bin/env bash
# Prints an environment's release history (spec DEP-09), newest first: every build deployed
# there, read from the git history of its deployment record (DEP-08). The deploy workflow
# commits that record once per deployment, so the record's history is the release history.
#
#   scripts/release-history.sh qa
#   scripts/release-history.sh --commits prod      # just the commits, newest first
#
# Columns: deployed at (UTC), kind (deploy, promotion, rollback, staged promotion, switch back;
# "-" for records made before kinds were recorded, 2026-12-22), version, commit, digest (short),
# workflow run. A deployment that overrode the prod test gate (DEP-03) is marked
# "OVERRIDDEN by <who>". --commits prints
# only the full commit SHAs, one per line, for use in other git commands. Reads the local
# clone: run `git fetch` first to include the latest deployments.
set -euo pipefail

usage() {
  echo "Usage: $0 [--commits] <dev|qa|prod>" >&2
  exit 2
}

commits_only=false
if [ "${1:-}" = "--commits" ]; then
  commits_only=true
  shift
fi
[ $# -eq 1 ] || usage
case "$1" in dev | qa | prod) ;; *) usage ;; esac

root=$(git rev-parse --show-toplevel)
file="tests/ContractDemo.E2E/environments/$1.json"
cd "$root"

# Each commit that touched the record, newest first. A commit that changed the file without
# a new deployment (an edit to baseURL, say) repeats the last deployment, so rows are kept
# only when deployedAt changes.
seen=""
git log --format=%H -- "$file" | while read -r rev; do
  row=$(git show "$rev:$file" 2> /dev/null \
    | jq -r '.deployment // empty
             | [.deployedAt, .version, .commitSha, (.digest // "" | ltrimstr("sha256:") | .[0:12]),
                (.workflowRun // ""), (.kind // "-"),
                (if .testGateOverride then "OVERRIDDEN by " + .testGateOverride.by else "" end)] | @tsv') || continue
  [ -n "$row" ] || continue
  at=${row%%$'\t'*}
  [ "$at" != "$seen" ] || continue
  seen=$at
  if $commits_only; then
    cut -f3 <<< "$row"
  else
    IFS=$'\t' read -r at version commit digest run kind override <<< "$row"
    printf '%s  %-16s %-8s %s  %s  %s%s\n' "$at" "$kind" "$version" "${commit:0:7}" "$digest" "$run" \
      "${override:+  $override}"
  fi
done
