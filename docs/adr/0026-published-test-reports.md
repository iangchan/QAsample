# 0026. Publish one Allure report of QA's test runs, with history, on GitHub Pages

- **Status:** Accepted
- **Date:** 2026-12-22
- **Related:** [0011](0011-test-tooling.md) (its "my own reporting, built in Phase 5"), spec DEP-10, DEP-14, CI-01

## Context

Each QA test run (DEP-10) kept its Bruno, Playwright and ZAP reports as artifacts for 30 days. That shows one run at a time: there is no history, no trend, and no way to see which tests are flaky short of opening runs one by one. The reports are zips to download, so nobody outside the project looks at them.

Building this also showed a problem with the artifacts themselves. The repository is public, so any signed-in GitHub user can download them, and Playwright records what a test types (the seed password at sign-in) in two places: its traces, which also hold request headers (the test-hooks key, sign-in cookies, tokens) and bodies, and the HTML report itself, which names each step after the text typed (`Fill "..."`). A report checked on 2026-12-22 had 88 session cookies for QA's test users in its traces and over 2,000 step names showing typed text. The first scrubbed QA run, with no retries and so no traces, removed 32 copies of the seed password, all from step names.

## Decision

- **Allure Report 3** builds one report from both suites: Playwright through `allure-playwright`, Bruno by converting its JUnit file so that a request is one test and its checks are steps (read as JUnit, each of its 500-odd checks would count as a test).
- **GitHub Pages** hosts it, at iangchan.github.io/QAsample, deployed by the test workflow through GitHub's own Pages actions, with no extra branch. Only QA runs publish; each replaces the last.
- **History lives in the published site.** Each run downloads `history.jsonl`, Allure adds the run, and the file is published with the report. No storage account, branch or service holds it.
- **Flaky** means needing a retry to pass in 10% or more of the last 30 runs (Allure's retry-failure-rate rule).
- **Reports are scrubbed before they leave the job.** `scripts/ci/scrub-test-reports.py` removes the seed password and hooks key in every encoding, auth headers, cookies, password-field values and token-shaped strings from every file, including inside zips, then scans again; anything left fails the run and nothing is uploaded. The public report also leaves traces out and hides typed text in step names.
- **Reporting never decides a run's result.** The prod gate reads the run's result, so the report steps carry on past their own failures with a warning.

## Options considered and rejected

- **My own dashboard** from Playwright's JSON and Bruno's JUnit files. Less to install, but it would rebuild what Allure already does (history, retries, flaky detection) and Allure is what SDET hiring managers recognise.
- **Allure 2 with the `allure-report-action` and a `gh-pages` branch.** The usual recipe, but it commits every report to a branch forever, and the action isn't maintained by GitHub.
- **Allure's self-hosted history service.** The documented way to keep Allure 3 history in CI, but it's another service to run and secure for one file.
- **Keeping traces in the public report.** They're the best debugging aid, but they hold the most sensitive data and most of the size. They stay in the run's (scrubbed) artifact.
- **Making the artifacts private.** Not possible for a public repository's workflow runs.

## Consequences

- Anyone can see the test history and each failure's screenshot without a GitHub account.
- History can lose a line if two QA runs finish together, or start again if the site is deleted. It's a record for people, not an audit trail; the runs themselves stay in GitHub Actions.
- The scrubber is a security control: if it misses a new kind of secret, that secret is published. Its tests run in CI, and any new secret a test uses must be added to its `--secret` list.
- Typed text is hidden in the public report, so a failing form test's steps show which fields were filled but not with what; the trace in the artifact has the values that aren't secret.
