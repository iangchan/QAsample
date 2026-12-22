# Test report (Allure)

Builds the published report of a test run: the Bruno API tests and the Playwright UI tests in
one [Allure Report](https://allurereport.org), with the history of earlier runs (trends, each
test's past results, flaky tests). Every QA test run publishes it to
[iangchan.github.io/QAsample](https://iangchan.github.io/QAsample/) (spec DEP-14,
[ADR 0026](../../docs/adr/0026-published-test-reports.md)).

| File | What it does |
|---|---|
| `build-report.sh <env>` | Gathers the results, continues the history from `HISTORY_URL` if set, and builds `build/site/` |
| `prepare-results.py` | Copies Playwright's Allure results without traces and with typed text hidden, and turns Bruno's JUnit file into one Allure test per request |
| `allurerc.mjs` | Report name, history (up to 100 runs) and the flaky rule |

## Try it locally

With Node.js 22, after a Playwright run with `ALLURE=1` (which writes `allure-results/`) and a
Bruno run (which writes `results/bruno-<env>.xml`):

```bash
npm ci
python3 -I ../../scripts/ci/scrub-test-reports.py ../ContractDemo.E2E/allure-results ../api/results
bash build-report.sh dev
```

Then open `build/site/index.html` through a local web server (the report doesn't load from
`file://`), for example `python3 -m http.server --directory build/site`.

## Secrets

The repository is public, so artifacts and the published report are readable by others.
`scripts/ci/scrub-test-reports.py` removes secrets from every report before the workflow
uploads anything, and fails the run if any are left (DEP-14). If a test starts using a new
secret, add it to the `--secret` list in `test-environment.yml`.
