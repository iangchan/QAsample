#!/usr/bin/env bash
# Build the Allure report for one test run (spec CI-13), into build/site/.
#
#   build-report.sh <env>
#
# Inputs (defaults suit a local run from this repo):
#   PLAYWRIGHT_RESULTS  Playwright's Allure results    (../ContractDemo.E2E/allure-results)
#   BRUNO_JUNIT         Bruno's JUnit file             (../api/results/bruno-<env>.xml)
#   HISTORY_URL         the published history.jsonl to continue from; unset starts a new history
#
# The published site is the only place history lives: each run downloads history.jsonl from
# it, Allure appends this run, and the new file is published with the report. A missing file
# (404) starts a new history; any other failure stops the build rather than lose the history.
set -euo pipefail

env=${1:?usage: build-report.sh <env>}
cd "$(dirname "$0")"

rm -rf build/allure-results build/history.jsonl
mkdir -p build

python3 -I prepare-results.py --out build/allure-results \
  --playwright "${PLAYWRIGHT_RESULTS:-../ContractDemo.E2E/allure-results}" \
  --bruno "${BRUNO_JUNIT:-../api/results/bruno-$env.xml}"

if [ -n "${HISTORY_URL:-}" ]; then
  status=$(curl -sS -o build/history.jsonl -w '%{http_code}' --retry 3 --max-time 60 "$HISTORY_URL") || status=000
  case $status in
    200)
      # Every line must be a JSON object, or this isn't the history file (a stray HTML page, say).
      if ! python3 -I -c 'import json,sys; [json.loads(l) for l in open(sys.argv[1]) if l.strip()]' build/history.jsonl; then
        echo "::error::$HISTORY_URL isn't a history file. Not building, so the history isn't lost."
        exit 1
      fi
      echo "History: continuing from $(grep -c . build/history.jsonl) earlier runs."
      ;;
    404)
      rm -f build/history.jsonl
      echo "History: none published yet, so this run starts it."
      ;;
    *)
      echo "::error::Couldn't fetch $HISTORY_URL (HTTP $status). Not building, so the history isn't lost."
      exit 1
      ;;
  esac
fi

rm -rf build/site
TEST_ENV=$env npx allure generate build/allure-results --config allurerc.mjs

cp build/history.jsonl build/site/history.jsonl
echo "Report: $(pwd)/build/site/index.html ($(grep -c . build/history.jsonl) runs of history)."
