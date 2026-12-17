#!/usr/bin/env bash
# Tests CI-07's change detection: runs the real "Compare with the base" step from ci.yml
# against a scratch git repo, with a fake gh standing in for GitHub's list of CI runs.
# Run it after changing that step:
#
#   scripts/ci/test-image-changes.sh [path/to/ci.yml]
#
# Needs bash, git and python3 with PyYAML. Creates nothing outside a temporary directory.
set -uo pipefail
here=$(cd "$(dirname "$0")" && pwd)
workflow=$(realpath "${1:-$here/../../.github/workflows/ci.yml}")
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

python3 - "$workflow" "$work/step.sh" <<'PY'
import sys, yaml
wf = yaml.safe_load(open(sys.argv[1]))
step = next(s for s in wf["jobs"]["changes"]["steps"] if s.get("name") == "Compare with the base")
open(sys.argv[2], "w").write(step["run"])
PY

# Fake gh: prints FAKE_RUNS (one sha per line, newest first), or fails if FAKE_GH_FAIL is set.
mkdir -p "$work/bin"
cat > "$work/bin/gh" <<'SH'
#!/usr/bin/env bash
[ -n "${FAKE_GH_FAIL:-}" ] && { echo "HTTP 403" >&2; exit 1; }
printf '%s\n' ${FAKE_RUNS:-}
SH
chmod +x "$work/bin/gh"

repo="$work/repo"
git init -q -b main "$repo"
cd "$repo"
git config user.email t@example.com
git config user.name test
commit() { mkdir -p "$(dirname "$1")"; echo "$RANDOM" >> "$1"; git add -A; git commit -qm "$1"; git rev-parse HEAD; }
P=$(commit src/app.cs)            # built and deployed, CI succeeded
A=$(commit src/fix.cs)            # app change whose CI run was rejected
B=$(commit .github/workflows/ci.yml)  # workflow-only fix
C=$(commit docs/readme.md)        # docs-only
git checkout -q -b rewritten "$P"
X=$(commit src/other.cs)          # a commit not in main's history (e.g. force-pushed away)
git checkout -q main

pass=0 fail=0
check() { # name expected event head runs [extra env...]
  local name=$1 expected=$2 event=$3 head=$4 runs=$5; shift 5
  local out="$work/out" log="$work/log"
  : > "$out"
  env PATH="$work/bin:$PATH" EVENT="$event" GITHUB_SHA="$head" GITHUB_OUTPUT="$out" PUSH_BEFORE="$(git rev-parse "$head^")" \
      IMAGE_INPUTS="Dockerfile src" GH_REPO=o/r GH_TOKEN=x PR_BASE="${PR_BASE:-}" FAKE_RUNS="$runs" "$@" \
      bash --noprofile --norc -eo pipefail "$work/step.sh" > "$log" 2>&1
  local got; got=$(sed -n 's/^image=//p' "$out")
  if [ "$got" = "$expected" ]; then pass=$((pass+1)); echo "ok   $name (image=$got)"
  else fail=$((fail+1)); echo "FAIL $name: expected image=$expected, got '${got}'"; sed 's/^/     /' "$log"; fi
}

check "today: app commit's run rejected, workflow fix pushed after it" true push "$B" "$P"
check "workflow-only change after a successful run" false push "$B" "$A $P"
check "docs-only after a run that built the skipped change" false push "$C" "$B $P"
check "chain: rejected app change, then two non-app commits" true push "$C" "$P"
check "no successful run on record" true push "$B" ""
check "run lookup fails" true push "$B" "" FAKE_GH_FAIL=1
check "newest success isn't in this history: skip it" true push "$B" "$X $P"
check "re-run of this commit: its own success isn't the base" true push "$A" "$A $P"
check "manual run always builds" true workflow_dispatch "$C" "$B $P"
PR_BASE=$A check "PR changing only docs" false pull_request "$C" ""
PR_BASE=$P check "PR changing the app" true pull_request "$C" ""

echo "$pass passed, $fail failed"
[ "$fail" -eq 0 ]
