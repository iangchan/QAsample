#!/usr/bin/env bash
# Runs the OWASP ZAP baseline scan of the web UI: tests/security/zap-baseline.sh <qa|dev>
#
#   1. Signs in to the web UI as viewer1 (read-only), the way a browser does: reads the sign-in
#      form's anti-forgery token, posts the form, keeps the sign-in cookie, and checks it works.
#   2. Runs ZAP's baseline scan in its official container: about a minute of crawling from the
#      home page, sending the sign-in cookie with every request, then ZAP checks every response.
#      Passive only: nothing is attacked. ZAP doesn't submit POST forms, and every action that
#      changes data is a POST (with an anti-forgery token), so the scan can't change anything.
#   3. check_zap.py removes any copy of the password or the cookie from the reports, summarizes
#      the findings, and fails the run on a high-risk finding (NFR-03). Medium and low findings
#      are listed as warnings. zap-rules.tsv ignores rules that don't apply, each with a reason.
#
# Results, including ZAP's HTML and JSON reports, go to tests/security/results/.
#
# Secrets: SEED_PASSWORD comes from the environment (CI sets it from the GitHub Environment) or,
# locally, from tests/ContractDemo.E2E/.env.<env>, as for the other suites. It's never printed or
# put on a command line, and neither is the sign-in cookie: ZAP reads the cookie from a file
# only this run can read, deleted when the run ends.
#
# Settings, all optional: ZAP_IMAGE (pinned below), CONTAINER (docker or podman; docker if
# installed), ZAP_SPIDER_MINUTES (1), ZAP_USER (viewer1), ZAP_HEAP (Java's heap, 1g), ZAP_MEMORY (a memory cap for the
# container, e.g. 1500m; swap is capped to the same, so it can't spill into swap).
set -euo pipefail

env_name=${1:-}
if [[ "$env_name" != "qa" && "$env_name" != "dev" ]]; then
  echo "Usage: $0 <qa|dev>" >&2
  exit 2
fi

here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
e2e="$root/tests/ContractDemo.E2E"
results="$here/results"
# ZAP 2.17.1, its stable image of 2026-11-29, pinned by digest. Update the digest deliberately, as for actions.
zap_image=${ZAP_IMAGE:-ghcr.io/zaproxy/zaproxy@sha256:d0fa70b1d435b883ed66ab97f8b50a5406dc75e9fbaeef80a8884293c8f9437c}
spider_minutes=${ZAP_SPIDER_MINUTES:-1}
# ZAP's own launcher sizes Java from the host's memory, not the container's (a quarter of it),
# so set it: enough for a one-minute baseline, and the same on every machine.
zap_heap=${ZAP_HEAP:-1g}
user_name=${ZAP_USER:-viewer1}
if [ -n "${CONTAINER:-}" ]; then
  container=$CONTAINER
elif command -v docker > /dev/null; then
  container=docker
else
  container=podman
fi

# Reads KEY=value from a .env file without running it, as tests/load/run.sh does.
read_env_value() {
  local file=$1 name=$2 line value
  [ -f "$file" ] || return 0
  line=$(grep -E "^[[:space:]]*${name}[[:space:]]*=" "$file" | tail -n 1) || return 0
  value=${line#*=}
  value="${value#"${value%%[![:space:]]*}"}"
  value="${value%"${value##*[![:space:]]}"}"
  if [[ "$value" =~ ^\'(.*)\'$ || "$value" =~ ^\"(.*)\"$ ]]; then
    value=${BASH_REMATCH[1]}
  fi
  printf '%s' "$value"
}

env_file="$e2e/.env.$env_name"
SEED_PASSWORD=${SEED_PASSWORD:-$(read_env_value "$env_file" SEED_PASSWORD)}
if [ -z "$SEED_PASSWORD" ]; then
  echo "SEED_PASSWORD is not set. Set it in the environment or in ${env_file#"$root"/}." >&2
  exit 2
fi

record="$e2e/environments/$env_name.json"
base_url=$(jq -r '.baseURL // empty' "$record")
if [ -z "$base_url" ]; then
  echo "No baseURL in ${record#"$root"/}. Has $env_name been deployed?" >&2
  exit 2
fi
base_url=${base_url%/}

version=$(curl -fsS --retry 5 --retry-delay 10 --retry-all-errors --max-time 60 "$base_url/version")
tested="$env_name, $(jq -r '"\(.version) (\(.commitSha[0:7]))"' <<< "$version")"
echo "ZAP baseline scan of $tested at $base_url, signed in as $user_name."

rm -rf "$results"
mkdir -p "$results"
# ZAP runs as root inside the container, which with rootless podman is this user, and with
# docker can write here anyway. Its working folder is results/.
cp "$here/zap-rules.tsv" "$results/zap-rules.tsv"

work=$(mktemp -d)
chmod 700 "$work"
auth_props="$results/zap-auth.prop"
finish() {
  rm -rf "$work"
  rm -f "$auth_props"
}
trap finish EXIT

# 1. Sign in like a browser. The form's anti-forgery token is paired with a cookie, so both
# requests share one cookie jar. The password goes to curl on its standard input.
jar="$work/cookies.txt"
login_page=$(curl -fsS --max-time 60 -c "$jar" -b "$jar" "$base_url/account/login")
token=$(grep -o 'name="__RequestVerificationToken" type="hidden" value="[^"]*"' <<< "$login_page" | head -n 1 | sed 's/.*value="//; s/"$//') || true
if [ -z "$token" ]; then
  token=$(grep -o 'name="__RequestVerificationToken"[^>]*value="[^"]*"' <<< "$login_page" | head -n 1 | sed 's/.*value="//; s/"$//') || true
fi
if [ -z "$token" ]; then
  echo "Stopping before the scan: the sign-in page has no anti-forgery token." >&2
  exit 1
fi

status=$(printf 'UserName=%s&Password=%s&ReturnUrl=%%2F&__RequestVerificationToken=%s' \
    "$(jq -rn --arg v "$user_name" '$v | @uri')" \
    "$(SEED_PASSWORD="$SEED_PASSWORD" jq -rn 'env.SEED_PASSWORD | @uri')" \
    "$(jq -rn --arg v "$token" '$v | @uri')" \
  | curl -sS --max-time 60 -c "$jar" -b "$jar" -o /dev/null -w '%{http_code} %{redirect_url}' \
      -H 'Content-Type: application/x-www-form-urlencoded' --data-binary @- "$base_url/account/login")
if [[ "$status" != "302 $base_url/" ]]; then
  echo "Stopping before the scan: signing in as $user_name didn't succeed (got: $status)." >&2
  exit 1
fi

# The sign-in cookie (ASP.NET may split a large one into chunks: contractdemo.authC1, ...).
cookie=$(awk -F '\t' '$6 ~ /^contractdemo\.auth/ { printf "%s%s=%s", sep, $6, $7; sep="; " }' "$jar")
if [ -z "$cookie" ]; then
  echo "Stopping before the scan: signing in set no sign-in cookie." >&2
  exit 1
fi
check=$(curl -sS --max-time 60 -o /dev/null -w '%{http_code}' -H @- "$base_url/contracts" <<< "Cookie: $cookie")
if [ "$check" != "200" ]; then
  echo "Stopping before the scan: the sign-in cookie doesn't open the contract list (got: $check)." >&2
  exit 1
fi
echo "Signed in as $user_name."

# 2. ZAP's settings, in a file only this run can read: the cookie on every request (ZAP's
# Replacer), and no POST forms from the crawler.
umask 077
{
  echo "replacer.full_list(0).description=sign-in cookie"
  echo "replacer.full_list(0).enabled=true"
  echo "replacer.full_list(0).matchtype=REQ_HEADER"
  echo "replacer.full_list(0).matchstr=Cookie"
  echo "replacer.full_list(0).regex=false"
  echo "replacer.full_list(0).replacement=$cookie"
  echo "spider.postform=false"
} > "$auth_props"
umask 022

limits=()
if [ -n "${ZAP_MEMORY:-}" ]; then
  limits=(--memory "$ZAP_MEMORY" --memory-swap "$ZAP_MEMORY")
fi
echo "Scanning with $container ($zap_image)."
set +e
"$container" run --rm --user root "${limits[@]}" -v "$results:/zap/wrk:rw,Z" "$zap_image" \
  zap-baseline.py -t "$base_url/" -m "$spider_minutes" -c zap-rules.tsv -I \
    -r zap-report.html -J zap-report.json \
    -z "-Xmx$zap_heap -silent -configfile /zap/wrk/zap-auth.prop" \
  > "$results/zap-baseline.log" 2>&1
zap_status=$?
set -e
rm -f "$auth_props"
echo "ZAP finished (exit code $zap_status). Its output is in results/zap-baseline.log."

# 3. Clean the reports of secrets, summarize, and decide.
SEED_PASSWORD="$SEED_PASSWORD" ZAP_COOKIE="$cookie" python3 "$here/check_zap.py" \
  --results "$results" --rules "$here/zap-rules.tsv" --tested "$tested" --zap-status "$zap_status"
