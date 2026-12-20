#!/usr/bin/env bash
# Runs the load tests: tests/load/run.sh <qa|dev|local>   (local = the compose stack)
#
#   1. Resets the data, then a smoke check: one author signs in and creates one contract. If that
#      fails, the run stops here. Then seeds the large-dataset scenario (5,000 contracts).
#   2. Warms the app up for a minute at light load. Not counted, and the run stops if most of it failed.
#   3. The contract list under load (contract-list.jmx, NFR-01): 50 users, no pauses,
#      a 60-second ramp-up then 5 minutes at full load.
#   4. Simultaneous creates (concurrent-creates.jmx, CT-01): 30 users create at the same moment, 3 times.
#   5. Resets the data to the baseline, even if a step failed, so the other suites start clean.
#   6. check_results.py compares the results with the targets; the script exits 1 if one is missed.
#
# Results, including JMeter's HTML reports, go to tests/load/results/.
#
# Secrets: SEED_PASSWORD and TEST_HOOKS_KEY come from the environment (CI sets them from the GitHub
# Environment) or, locally, from tests/ContractDemo.E2E/.env.<env>, as for Bruno and Playwright.
# They're never printed or put on a command line.
#
# Settings, all optional: JMETER (the jmeter command), LOAD_USERS (50), LOAD_RAMPUP (60 s),
# LOAD_DURATION (360 s, ramp-up included), LOAD_CREATORS (30), LOAD_CREATES_PER_USER (3).
set -euo pipefail

env_name=${1:-}
if [[ "$env_name" != "qa" && "$env_name" != "dev" && "$env_name" != "local" ]]; then
  echo "Usage: $0 <qa|dev|local>   (prod has no test hooks and is never load-tested)" >&2
  exit 2
fi

here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
e2e="$root/tests/ContractDemo.E2E"
results="$here/results"
jmeter=${JMETER:-jmeter}
users=${LOAD_USERS:-50}
rampup=${LOAD_RAMPUP:-60}
duration=${LOAD_DURATION:-360}
creators=${LOAD_CREATORS:-30}
creates_per_user=${LOAD_CREATES_PER_USER:-3}

# Reads KEY=value from a .env file, the way tests/api/run.mjs does, without running the file.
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
TEST_HOOKS_KEY=${TEST_HOOKS_KEY:-$(read_env_value "$env_file" TEST_HOOKS_KEY)}
for name in SEED_PASSWORD TEST_HOOKS_KEY; do
  if [ -z "${!name}" ]; then
    echo "$name is not set. Set it in the environment or in ${env_file#"$root"/}." >&2
    exit 2
  fi
done

# JMeter's memory: enough for 50 users, and small enough to run beside other work.
export HEAP=${JMETER_HEAP:--Xms256m -Xmx768m}

# The address comes from the deployment record (DEP-08), like the other suites. The local stack
# has no deployment; BASE_URL (or BASE_URL in .env.local) can point at a different local address.
record="$e2e/environments/$env_name.json"
base_url=""
if [ "$env_name" = "local" ]; then
  base_url=${BASE_URL:-$(read_env_value "$env_file" BASE_URL)}
fi
base_url=${base_url:-$(jq -r '.baseURL // empty' "$record")}
if [ -z "$base_url" ]; then
  echo "No baseURL in ${record#"$root"/}. Has $env_name been deployed?" >&2
  exit 2
fi
base_url=${base_url%/}
protocol=${base_url%%://*}
hostport=${base_url#*://}
host=${hostport%%:*}
port=""
[[ "$hostport" == *:* ]] && port=${hostport##*:}

# Calls a test hook. The key goes to curl on its standard input, not its command line.
test_hook() {
  local path=$1 body=${2:-}
  local args=(-fsS --max-time 300 -X POST -H @- -o /dev/null)
  if [ -n "$body" ]; then
    args+=(-H 'Content-Type: application/json' --data "$body")
  fi
  printf 'X-Test-Key: %s\n' "$TEST_HOOKS_KEY" | curl "${args[@]}" "$base_url$path"
}

reset_data() {
  echo "Resetting $env_name's data to the baseline."
  test_hook /api/test/reset || echo "::warning::Resetting $env_name's data failed. Reset it before the next test run."
}

version=$(curl -fsS --retry 5 --retry-delay 10 --retry-all-errors --max-time 60 "$base_url/version")
tested="$env_name, $(jq -r '"\(.version) (\(.commitSha[0:7]))"' <<< "$version")"
echo "Load testing $tested at $base_url."

rm -rf "$results"
mkdir -p "$results"

# The seed password reaches JMeter in a properties file only this user can read, already
# encoded as a JSON string (so any character is safe in the sign-in body), and escaped for a
# properties file. Deleted when the run ends. Never on a command line, so never in jmeter.log.
secrets_props=$(mktemp)
chmod 600 "$secrets_props"
SEED_PASSWORD="$SEED_PASSWORD" python3 -c '
import json, os
value = json.dumps(os.environ["SEED_PASSWORD"])
print("seedPasswordJson=" + value.replace("\\", "\\\\"))' > "$secrets_props"

finish() {
  rm -f "$secrets_props"
  reset_data
}
trap finish EXIT
run_jmeter() {
  local plan=$1 name=$2
  shift 2
  "$jmeter" -n -t "$here/$plan" -q "$here/load.properties" -q "$secrets_props" \
    -Jprotocol="$protocol" -Jhost="$host" -Jport="$port" \
    -l "$results/$name.jtl" -j "$results/$name.log" "$@"
}

echo "Resetting the data."
test_hook /api/test/reset

# Smoke check: one author signs in and creates one contract. If either fails, stop now,
# before seeding 5,000 contracts and loading the app.
echo "Smoke check: one sign-in and one create."
run_jmeter concurrent-creates.jmx smoke -Jcreators=1 -JcreatesPerUser=1 -Jsample_variables=referenceNumber
python3 "$here/check_results.py" --precheck --creates "$results/smoke.jtl"

echo "Seeding the large-dataset scenario (5,000 contracts)."
test_hook /api/test/seed '{"scenario": "large-dataset"}'

echo "Warming up: 5 users for 60 s (not counted)."
run_jmeter contract-list.jmx warm-up -Jusers=5 -Jrampup=10 -Jduration=60
# If the warm-up mostly failed (no sign-in, wrong address, app down), stop here rather than
# spend 6 minutes recording failures.
python3 "$here/check_results.py" --precheck --list "$results/warm-up.jtl"

echo "Contract list: $users users, $rampup s ramp-up, $duration s in all."
run_jmeter contract-list.jmx contract-list -Jusers="$users" -Jrampup="$rampup" -Jduration="$duration" \
  -e -o "$results/contract-list-report"

echo "Simultaneous creates: $creators users, $creates_per_user rounds."
run_jmeter concurrent-creates.jmx concurrent-creates -Jcreators="$creators" -JcreatesPerUser="$creates_per_user" \
  -Jsample_variables=referenceNumber -e -o "$results/concurrent-creates-report"

python3 "$here/check_results.py" \
  --list "$results/contract-list.jtl" --skip-seconds "$rampup" \
  --creates "$results/concurrent-creates.jtl" --expected-creates $((creators * creates_per_user)) \
  --tested "$tested"
