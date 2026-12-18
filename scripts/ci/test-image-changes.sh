#!/usr/bin/env bash
# Tests the image decisions of CI-07 and ADR 0020 against a scratch git repo, with a fake
# docker standing in for GHCR. It runs the real steps from the workflows:
#   - ci.yml, "Look for an image of this content": does this run build an image?
#   - deploy-dev.yml, "Resolve the digest": which image, if any, does dev get?
# Run it after changing either step, or scripts/ci/image-inputs.sh:
#
#   scripts/ci/test-image-changes.sh [path/to/ci.yml] [path/to/deploy-dev.yml]
#
# Needs bash, git, jq and python3 with PyYAML. Creates nothing outside a temporary directory.
set -uo pipefail
here=$(cd "$(dirname "$0")" && pwd)
ci=$(realpath "${1:-$here/../../.github/workflows/ci.yml}")
deploy=$(realpath "${2:-$here/../../.github/workflows/deploy-dev.yml}")
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

extract() { # workflow job step out
  python3 - "$@" <<'PY'
import sys, yaml
wf, job, name, out = sys.argv[1:]
step = next(s for s in yaml.safe_load(open(wf))["jobs"][job]["steps"] if s.get("name") == name)
open(out, "w").write(step["run"])
PY
}
extract "$ci" changes "Look for an image of this content" "$work/ci-step.sh"
extract "$deploy" resolve "Resolve the digest" "$work/deploy-step.sh"

# Fake docker: `docker buildx imagetools inspect <image>:<tag> [...]`. FAKE_TAGS lists the tags
# GHCR has, as tag=digest pairs. FAKE_DOCKER_FAIL makes every lookup fail as unauthorized.
mkdir -p "$work/bin"
cat > "$work/bin/docker" <<'SH'
#!/usr/bin/env bash
[ "$1 $2 $3" = "buildx imagetools inspect" ] || { echo "fake docker: unexpected: $*" >&2; exit 2; }
[ -n "${FAKE_DOCKER_FAIL:-}" ] && { echo "ERROR: unexpected status: 401 Unauthorized" >&2; exit 1; }
tag=${4##*:}
for pair in ${FAKE_TAGS:-}; do
  [ "${pair%%=*}" = "$tag" ] && { printf '{"digest":"%s"}\n' "${pair#*=}"; exit 0; }
done
echo "ERROR: $4: not found" >&2
exit 1
SH
chmod +x "$work/bin/docker"

repo="$work/repo"
git init -q -b main "$repo"
cd "$repo"
git config user.email t@example.com
git config user.name test
mkdir -p scripts/ci
cp "$here/image-inputs.sh" scripts/ci/
commit() { mkdir -p "$(dirname "$1")"; echo "${2:-$RANDOM}" > "$1"; git add -A; git commit -qm "$1"; git rev-parse HEAD; }
key() { scripts/ci/image-inputs.sh key "$1"; }

P=$(commit src/app.cs v1)              # built, published and deployed
A=$(commit src/app.cs v2)              # app change whose CI run was rejected
B=$(commit .github/workflows/ci.yml)   # workflow-only fix pushed after it
C=$(commit docs/readme.md)             # docs-only
R=$(commit src/app.cs v1)              # revert of A: same content as P
D=$(commit docs/other.md)              # docs-only after the revert
kP=$(key "$P") kA=$(key "$A")
[ "$kP" = "$(key "$R")" ] && [ "$kA" = "$(key "$B")" ] && [ "$kA" = "$(key "$C")" ] && [ "$kP" != "$kA" ] \
  || { echo "FAIL content keys don't behave as content-addressed"; exit 1; }

pass=0 fail=0
report() { # name ok log
  if [ "$2" = ok ]; then pass=$((pass+1)); echo "ok   $1"
  else fail=$((fail+1)); echo "FAIL $1: $2"; sed 's/^/     /' "$3"; fi
}

ci_check() { # name expected head tags [extra env...]
  local name=$1 expected=$2 head=$3 tags=$4; shift 4
  git checkout -q --detach "$head"
  : > "$work/out"
  env PATH="$work/bin:$PATH" IMAGE_NAME=ghcr.io/o/app RUNNER_TEMP="$work" GITHUB_OUTPUT="$work/out" \
      FORCE=false FAKE_TAGS="$tags" "$@" bash --noprofile --norc -e "$work/ci-step.sh" > "$work/log" 2>&1
  local got; got=$(sed -n 's/^image=//p' "$work/out")
  if [ "$got" = "$expected" ]; then report "CI: $name (image=$got)" ok
  else report "CI: $name" "expected image=$expected, got '$got'" "$work/log"; fi
}

deploy_check() { # name expected head tags [extra env...]   expected: a digest, "none" or "fails"
  local name=$1 expected=$2 head=$3 tags=$4; shift 4
  git checkout -q --detach "$head"
  : > "$work/out"
  local rc=0
  env PATH="$work/bin:$PATH" RUNNER_TEMP="$work" GITHUB_OUTPUT="$work/out" EVENT=workflow_run INPUT_DIGEST= \
      HEAD_SHA="$head" CI_RUN_URL=https://ci/run IMAGE_NAME=ghcr.io/o/app FAKE_TAGS="$tags" "$@" \
      bash --noprofile --norc -e "$work/deploy-step.sh" > "$work/log" 2>&1 || rc=$?
  local got; got=$(sed -n 's/^digest=//p' "$work/out")
  if [ "$rc" -ne 0 ]; then got=fails; elif [ -z "$got" ]; then got=none; fi
  if [ "$got" = "$expected" ]; then report "deploy: $name ($got)" ok
  else report "deploy: $name" "expected $expected, got $got" "$work/log"; fi
}

# Does CI build?
ci_check "first build: no image of any kind" true "$P" ""
ci_check "image of this content exists" false "$P" "content-$kP=sha256:p"
ci_check "today: app change's run rejected, workflow fix pushed after it" true "$B" "content-$kP=sha256:p"
ci_check "docs-only after the workflow fix's run published" false "$C" "content-$kP=sha256:p content-$kA=sha256:b"
ci_check "revert to content that has an image" false "$R" "content-$kP=sha256:p content-$kA=sha256:b"
ci_check "forced rebuild of existing content" true "$P" "content-$kP=sha256:p" FORCE=true
ci_check "registry lookup fails: build to be safe" true "$C" "content-$kA=sha256:b" FAKE_DOCKER_FAIL=1
ci_check "PR changing only docs" false "$C" "content-$kA=sha256:b"
ci_check "PR changing the app" true "$A" "content-$kP=sha256:p"

# What does dev get?
deploy_check "run published an image for its commit" sha256:b "$B" "$B=sha256:b content-$kA=sha256:b"
deploy_check "docs-only commit: dev keeps its build" none "$C" "$B=sha256:b content-$kA=sha256:b"
deploy_check "docs-only after a revert: dev keeps its build" none "$D" "$P=sha256:p content-$kP=sha256:p"
deploy_check "revert: the earlier image of the same content" sha256:p "$R" "$P=sha256:p content-$kP=sha256:p"
deploy_check "revert, but no image of its content: fail loudly" fails "$R" "$B=sha256:b content-$kA=sha256:b"
deploy_check "registry lookup fails: fail loudly" fails "$B" "" FAKE_DOCKER_FAIL=1
deploy_check "manual deploy uses the given digest" sha256:m "$C" "" EVENT=workflow_dispatch INPUT_DIGEST=sha256:m

echo "$pass passed, $fail failed"
[ "$fail" -eq 0 ]
