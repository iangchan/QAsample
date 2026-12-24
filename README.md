# ContractDemo

[![CI](https://github.com/iangchan/QAsample/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/iangchan/QAsample/actions/workflows/ci.yml)
[![QA tests (the prod gate)](https://github.com/iangchan/QAsample/actions/workflows/test-environment.yml/badge.svg?branch=main)](https://iangchan.github.io/QAsample/)
[![CodeQL](https://github.com/iangchan/QAsample/actions/workflows/codeql.yml/badge.svg?branch=main)](https://github.com/iangchan/QAsample/actions/workflows/codeql.yml)
[![Prod's version: see the latest release](https://img.shields.io/github/v/release/iangchan/QAsample?label=prod)](https://github.com/iangchan/QAsample/releases/latest)

A contract lifecycle management app, built as the **system under test** for a QA automation and DevOps portfolio.

**[Try the live demo](https://ca-contractdemo-prod.yellowbeach-8e367f78.centralus.azurecontainerapps.io)**: the sign-in page lists a demo account for each role and the shared password. The data is fictional and restored every Monday. The first visit after a quiet spell may take up to a minute while the free-tier database wakes up.

The business rules were chosen to be worth testing:
- a state machine with role-based transitions
- separation of duties
- a value threshold that requires a second approver
- time-dependent renewals and expiry
- optimistic concurrency
- an append-only audit trail

Every rule has a requirement ID in the [specification](docs/specification.md), so tests can trace back to it.

## Status

| Phase | Scope | Status |
|---|---|---|
| 1 | App, containers, unit tests | ✅ Done |
| 2 | CI on GitHub Actions (build, scan, test, publish image) | ✅ Done: format, build and migration checks, unit tests with coverage floors, CodeQL, gitleaks, Trivy, SBOM and Terraform checks. A separate integration-test layer was planned and then dropped, since the API and UI tests already run against the real database ([ADR 0022](docs/adr/0022-no-integration-test-layer.md)) |
| 3 | Azure infrastructure with Terraform, deploy to dev | ✅ Done: dev is live and deploys automatically after CI passes on `main` |
| 4 | QA and prod environments, promotion by hand ([ADR 0016](docs/adr/0016-separate-promotion-workflows.md)) | ✅ Live: QA and prod run from one shared Terraform module, and every release goes dev → QA → prod through the test gate. Each published image is tagged with its version (`v<version>`), `scripts/release-history.sh` lists what ran in each environment, and every prod deployment updates a [GitHub Release](https://github.com/iangchan/QAsample/releases) whose Latest is what prod runs. Prod is the public demo: it lists its demo accounts on the sign-in page, and scheduled jobs restore the demo data every Monday and run the daily job, always on the app's own image ([ADR 0021](docs/adr/0021-scheduled-jobs-run-the-app-image.md)). Deploys are blue/green: each new version is checked at its own address before visitors are moved to it ([ADR 0025](docs/adr/0025-blue-green-deploys.md)) |
| 5 | API tests (Bruno CLI) and UI tests (Playwright TypeScript), test reporting | ✅ Done: the Playwright suite (647 tests in Chromium, Firefox and WebKit, including Swagger UI) runs against QA after every promotion, with every QA run published as an Allure report with history at [iangchan.github.io/QAsample](https://iangchan.github.io/QAsample/), and passes there, on dev and locally. The Bruno API tests (159 requests on QA, including security and every role the permission matrix denies) run first in the same run, so the prod gate needs both. Every prod promotion ends with the Bruno smoke tests (read-only), against prod itself |
| 6 | Load tests (JMeter), security and accessibility scans, Prometheus/Grafana | ✅ Done: Trivy, CodeQL and gitleaks scans run in CI, the Playwright suite scans every page for accessibility and checks that saved text can't inject HTML, an OWASP ZAP baseline scan of the web UI is part of every QA test run, and JMeter load tests run against QA by hand and every Sunday. Every environment sends metrics to Grafana Cloud through OpenTelemetry, and prod has an uptime check and email alerts, all set up with Terraform |

## Screenshots

From QA's test run for release 0.2.25 (the same run that cleared it for prod), and prod's monitoring:

| | |
|---|---|
| [![Playwright report: the contract lifecycle tests, all passing](docs/screenshots/playwright-report.png)](docs/screenshots/playwright-report.png)<br>**Playwright:** 644 tests in three browsers, all passing. Each test names the requirement it checks. | [![Bruno report: 125 requests, 0 failures](docs/screenshots/bruno-report.png)](docs/screenshots/bruno-report.png)<br>**Bruno API tests:** 125 requests and 186 tests, no failures. |
| [![ZAP report: no high, medium or low alerts](docs/screenshots/zap-report.png)](docs/screenshots/zap-report.png)<br>**OWASP ZAP baseline scan:** no high, medium or low alerts. | [![Grafana alert rules: five prod rules, all normal](docs/screenshots/grafana-alert-rules.png)](docs/screenshots/grafana-alert-rules.png)<br>**Grafana alerts:** prod's five rules, managed by Terraform. |

[![Grafana dashboard for prod](docs/screenshots/grafana-dashboard.png)](docs/screenshots/grafana-dashboard.png)
**Grafana dashboard (prod, last 24 hours):** visitors, sign-ins, contract actions, requests and the .NET runtime.

## Tech stack

| Area | Choice |
|---|---|
| App | ASP.NET Core 10 (MVC + REST API), C# |
| Data | Azure SQL / SQL Server 2022, EF Core migrations |
| Auth | ASP.NET Core Identity (cookies for the UI, JWT bearer for the API), role-based access control |
| Containers | Multi-stage Dockerfile, Azure Linux distroless non-root runtime image, Docker Compose |
| Unit tests | xUnit v3 on Microsoft Testing Platform |
| API tests | Bruno CLI |
| Test report | Allure Report, published on GitHub Pages |
| UI tests | Playwright TypeScript, axe-core |
| Load tests | Apache JMeter |
| Security scan | OWASP ZAP (baseline scan) |
| Infrastructure | Terraform on Azure Container Apps, Azure SQL, Key Vault |
| Observability | OpenTelemetry metrics to Grafana Cloud, with alerts and an uptime check managed by Terraform; an Azure cost budget |

## Architecture

```mermaid
flowchart LR
    UI["MVC controllers<br/>(web UI)"] --> App
    API["API controllers<br/>/api/v1"] --> App
    Job["Daily job<br/>(scheduled)"] --> App
    App["Application<br/>use cases, permissions"] --> Domain["Domain<br/>state machine, business rules"]
    Infra["Infrastructure<br/>EF Core, Identity, clock"] --> App
    Infra --> DB[(SQL Server)]
```

- **Domain** holds every business rule and has no framework dependencies.
- **Application** holds the use cases and permission checks. The web UI and the API call the *same* use cases, so API and UI tests exercise identical rules. Admin features are web-UI only, and there is deliberately no Admin API.
- **Infrastructure** provides the database, Identity and the clock.
- **Web** is the composition root: MVC screens, REST API, health and version endpoints, and test hooks.

The reasoning behind each major choice (hosting, promotion, test tools and more) is in the [architecture decision records](docs/adr/README.md).

## Run it locally

You need Docker or Podman with Compose, and about 3 GB of free RAM: SQL Server is capped at 2 GB (its minimum) and the app at 1 GB.

```bash
docker compose up --build
```

Then open http://localhost:8080. The database is migrated and seeded on first start, which takes about 30 seconds while SQL Server boots.

### Demo accounts

All seeded users share the local password `LocalOnly-Pa55phrase!`. It's defined in [compose.yaml](compose.yaml) and is local-only.

Each role has an active account you can sign in as, and a deactivated one (it can't sign in), so every role and status combination exists.

| Roles | Active | Deactivated |
|---|---|---|
| Viewer | `viewer1`, `viewer2` | `viewer3` |
| Author | `author1`, `author2` | `author3` |
| Reviewer | `reviewer1` | `reviewer2` |
| Approver | `approver1`, `approver2` | `approver3` |
| Admin | `admin1` | `admin2` |
| Author + Approver (for separation-of-duties tests) | `author.approver` | `author.approver2` |

The live demo (prod) has the same accounts, and its sign-in page lists one per role with prod's own shared password. Visitors can do anything those roles allow; a scheduled job restores the demo data every Monday at 05:00 UTC ([spec §10.4](docs/specification.md)), and for the hour before, every page shows a banner warning of it (DM-04). To show the list locally, start the app with `Demo__Enabled=true`; to see the banner, also set `Demo__ResetDay` and `Demo__ResetHourUtc` to a time less than an hour away.

### API quick start

Get a token:

```bash
curl -s -X POST http://localhost:8080/api/v1/auth/token -H "Content-Type: application/json" -d '{"userName":"author1","password":"LocalOnly-Pa55phrase!"}'
```

Then call the API with the `accessToken` from the response:

```bash
curl -s http://localhost:8080/api/v1/contracts -H "Authorization: Bearer <accessToken>"
```

The OpenAPI description is at http://localhost:8080/openapi/v1.json, with Swagger UI at http://localhost:8080/swagger. Both are disabled in production. A copy is committed as [`docs/openapi.json`](docs/openapi.json), and CI fails any image whose API doesn't match it, so after changing the API, build the image and update the file:

```bash
docker build -t contractdemo:local .
scripts/ci/check-openapi.sh contractdemo:local --write
```

### Test hooks

In dev and QA, `/api/test/*` endpoints reset data, load scenarios, move the application clock and run the daily job on demand. They require the `X-Test-Key` header (`local-test-key` locally) and don't exist in production. See [spec §10.3](docs/specification.md).

Reset to the baseline dataset:

```bash
curl -X POST http://localhost:8080/api/test/reset -H "X-Test-Key: local-test-key"
```

Jump 40 days ahead:

```bash
curl -X PUT http://localhost:8080/api/test/clock -H "X-Test-Key: local-test-key" -H "Content-Type: application/json" -d '{"advanceDays":40}'
```

Run the daily job (activate, renew, expire, notify):

```bash
curl -X POST http://localhost:8080/api/test/jobs/daily -H "X-Test-Key: local-test-key"
```

In prod there are no test hooks: the same jobs run on a schedule, from the app's own image in job mode (`--job daily`, `--job demo-reset`), which runs one job and exits ([ADR 0021](docs/adr/0021-scheduled-jobs-run-the-app-image.md)).

## Unit tests

With a local .NET 10 SDK:

```bash
dotnet test --solution ContractDemo.slnx
```

Without one, the same command runs in the SDK container:

```bash
scripts/dotnet.sh test --solution ContractDemo.slnx
```

Tests are tagged with the requirement they cover, e.g. `[Trait("Requirement", "BR-03")]`.

## Continuous integration

[`ci.yml`](.github/workflows/ci.yml) runs on every pull request and every push to `main` ([spec §10.5](docs/specification.md)):

1. **Build and unit test:** formatting check, Release build with warnings as errors, a check for EF Core model changes without a migration, and the unit tests. Coverage for each assembly is shown in the job summary, and the build fails if the Domain or Application layer drops below its floor (spec CI-11). Test results (TRX, JUnit) and Cobertura coverage are uploaded as artifacts.
2. **Image:** only when GHCR has no image yet for what goes into it (`src/`, the Dockerfile, build props), so docs, test, workflow and infrastructure changes get no new image, version or deploy (spec CI-07). Images are content-addressed: each is tagged with a hash of its inputs ([`scripts/ci/image-inputs.sh`](scripts/ci/image-inputs.sh)), and CI checks the registry for that tag, so a run that failed or was rejected can't leave an app change unbuilt ([ADR 0020](docs/adr/0020-content-addressed-images.md)). A manual run with `force` rebuilds anyway. The version is `0.2.<number of commits that changed the image>`, and `/version` also reports the CI run that built it (CI-08). Builds the container image, then smoke-checks it with [`scripts/ci/smoke-check-image.sh`](scripts/ci/smoke-check-image.sh). The check confirms it starts, reports the right version and commit, and has no test hooks in Production. [`scripts/ci/check-openapi.sh`](scripts/ci/check-openapi.sh) then checks that the API it serves matches `docs/openapi.json` (CI-12). Trivy then fails the build on any high or critical vulnerability. On `main`, the image is pushed to GHCR, tagged with the commit SHA, its content hash and its version, with an SBOM and provenance attestation, and the commit is tagged `v<version>` (DEP-09).
3. **Terraform:** `terraform fmt -check` and `terraform validate` on every root module under `infra/`, with no Azure credentials (CI-09). `plan` and `apply` are run by hand; [ADR 0003](docs/adr/0003-use-terraform.md) explains why CI doesn't plan.
4. **Secret scan:** gitleaks scans every commit in the history, with values redacted in the log (CI-10). [`.gitleaks.toml`](.gitleaks.toml) allowlists only exact values that are public on purpose, such as the local test hooks key.

[`codeql.yml`](.github/workflows/codeql.yml) adds CodeQL analysis of the C# code on every pull request and push (code scanning is free for public repos only, so it would be skipped if the repo went private), and [Dependabot](.github/dependabot.yml) proposes weekly dependency updates. Actions are pinned to commit SHAs ([ADR 0015](docs/adr/0015-pin-ci-dependencies.md)).

> **In practice:** on 2026-12-10 the Trivy gate blocked an image that built and passed every test, because a HIGH glibc vulnerability in the .NET base image had been published since the same image last passed, three days earlier. See [case study 0001](docs/case-studies/0001-trivy-blocked-vulnerable-base-image.md).
>
> On 2026-12-13 a dev deploy failed at its migration step because GitHub ran the job on an AWS-hosted runner, where the Azure SDK's default sign-in chain stops at AWS's metadata service. Dev stayed on the last good version, and the step now names the identity it signs in with. See [case study 0003](docs/case-studies/0003-deploy-failed-on-aws-hosted-runner.md).
>
> On 2026-12-15 the first promotion to prod tested the pipeline's own guardrail: the build had deployed cleanly to QA but had no QA test run, and the gate refused it as specified, before any Azure sign-in. Prod takes only builds with a passing QA test run for their exact digest, or an override with a written, recorded reason. See [case study 0007](docs/case-studies/0007-prod-gate-blocked-untested-build.md).
>
> On 2026-12-19 a planned drill rolled prod back to the previous build and forward again. Once approved, the rollback was verified and smoke-tested in 3½ minutes, with no change to the database. A "rollback" to a build that had passed QA but never run in prod was refused, so rollback can't be used to skip the test gate. See [case study 0010](docs/case-studies/0010-prod-rollback-drill.md).

The smoke check also runs locally. Build an image, then pass it the commit and version you built it with:

```bash
docker build -t contractdemo:local --build-arg GIT_SHA=local --build-arg APP_VERSION=0.1.0-local .
```

```bash
scripts/ci/smoke-check-image.sh contractdemo:local local 0.1.0-local
```

## Deployment

The image CI built is the image every environment runs: it's promoted by digest, never rebuilt ([ADR 0004](docs/adr/0004-promote-one-image-digest.md), [ADR 0016](docs/adr/0016-separate-promotion-workflows.md), spec §10.6). A release goes through five workflows; the two promotions are the only steps a person starts, because they're the two release decisions. A prod deploy also waits for a required reviewer's approval, given after the test gate passes (spec DEP-11):

| # | Workflow | Starts | Does |
|---|---|---|---|
| 1 | [CI](.github/workflows/ci.yml) | On a push to `main` | Builds, tests and scans the image, and publishes it to GHCR |
| 2 | [Deploy to dev](.github/workflows/deploy-dev.yml) | When CI publishes an image, or a revert brings back an earlier build | Migrates, deploys and verifies the image on dev |
| 3 | [Promote to QA](.github/workflows/promote-qa.yml) | **By hand** | Deploys the build dev is running to QA, then starts step 4 |
| 4 | [Test environment](.github/workflows/test-environment.yml) | After each QA promotion, or by hand | Runs the Bruno API tests, the Playwright suite, then the [ZAP security scan](#security-scan), against QA as `Tests on qa: <digest>` |
| 5 | [Promote to prod](.github/workflows/promote-prod.yml) | **By hand**, then approved by a reviewer | Checks that step 4 passed for the build QA is running (or takes a recorded override), waits for a required reviewer to approve, deploys it beside the live version, runs the Bruno smoke tests against it, then moves visitors to it |
| 5b | [Stage prod](.github/workflows/stage-prod.yml), then [Finish prod staging](.github/workflows/finish-prod-staging.yml) | **By hand**, each approved by a reviewer | Instead of step 5, to try a release by hand first: Stage prod does the same but leaves visitors where they are; Finish prod staging then moves them to the staged version, or discards it |

The [load tests](#load-tests) aren't one of these steps: they run against QA by hand or every Sunday, and only report.

Every deploy uses the same [reusable workflow](.github/workflows/deploy.yml), and every deploy is **blue/green** ([ADR 0025](docs/adr/0025-blue-green-deploys.md), spec DEP-12):

1. Sign in to Azure with OIDC and apply the image's migrations. They must not break the version still serving visitors (spec DB-03).
2. Start the image as a new revision beside the live one, with no visitors.
3. Check the new revision at its own address: the right version, commit and image, and `/health/ready`. In prod, the Bruno smoke tests run there too.
4. Move all visitors to it, then turn the old revision off. The old revision is kept, not deleted, so Finish prod staging's "switch back" can turn it on again in about a minute, with no migrations. If a check fails, the new revision is turned off instead, and visitors never reach it.
5. Move any scheduled jobs (prod only) to the same image, and record the deployment in the E2E tests' environment file, with its kind (promotion, rollback, staged promotion, switch back), the gate's reason and any test-gate override.

In prod, Promote to prod stages and finishes in one run, doing all five steps, for small changes. To try a change by hand first, Stage prod stops after step 3 and gives the new version's own address; Finish prod staging later does steps 4 and 5 (after checking it again), or discards it. Anything done on a staged version is real data, shared with the live version, so the smoke tests only read. Each published image is tagged with its version, in GHCR (`contractdemo:<version>`) and as a git tag on its commit (`v<version>`). What ran where is each environment's deployment record, committed once per deployment, so its history is the release history:

```bash
scripts/release-history.sh prod     # every build deployed to prod, newest first, with its kind
scripts/release-notes.sh prod       # the GitHub Release notes for what prod runs now
```

The git tag is a label, not a gate: GitHub won't let a workflow's own token tag a commit that changes a workflow file once it's no longer the newest commit, so in that case CI warns and shows the command to add the tag by hand.

After each prod deployment, [Prod release](.github/workflows/prod-release.yml) publishes or updates the [GitHub Release](https://github.com/iangchan/QAsample/releases) for that version and marks it Latest, so Latest is always what prod runs, even after a rollback. Its notes come from the deployment records: what the build is, every commit since the build prod ran before it, and each time it was deployed to prod, with the kind and reason (spec DEP-13). Like the tag, it warns rather than fails, and it can be run by hand to rebuild it.

> **In practice:** on 2026-12-21/22 every prod path ran on prod itself: Stage prod, switch to the staged version, Promote to prod, switch back and discard, with no visitor interruption. Switch back took 2½ minutes from approval. The tests found a race with Azure on the first dev deploy (which failed safely), a design that mixed two release styles in one workflow, and Azure deleting turned-off versions that switch back needs. All three were fixed. See [case study 0013](docs/case-studies/0013-blue-green-deploys-on-prod.md).

> **In practice:** on 2026-12-19 a drill deleted QA completely and rebuilt it from Terraform. The 22 resources came back in under 5 minutes, but getting QA's tests green took nearly two hours: the rebuild found a registry sign-in that only worked because of a token set by hand, a failed revision the deploy couldn't retry, and API tests that relied on data from an earlier UI test run. All three were fixed. See [case study 0011](docs/case-studies/0011-qa-teardown-and-rebuild-drill.md).

### Setting up or rebuilding an environment

Terraform creates everything in Azure. Two steps happen outside it, once per environment, and again after it's rebuilt:

```bash
cp infra/.env.example infra/.env                  # once: fill in the subscription and tenant IDs
set -a; source infra/.env; set +a
terraform -chdir=infra/envs/qa init
terraform -chdir=infra/envs/qa apply
scripts/grant-sql-identities.sh qa                # database users for the app and the deploy (go-sqlcmd)
scripts/github-environment.sh qa                  # the qa GitHub Environment's variables and secrets
```

Then promote a build to it as usual. The grants script opens the SQL server's firewall to your IP only while it runs. The GitHub script copies the secrets from the environment's Key Vault without printing them. For prod, the grants script also sets up the demo reset's maintenance identity and denies the app any change to audit history; run it again after the first deploy if it says the audit table doesn't exist yet.

## End-to-end tests

UI tests use Playwright TypeScript in [`tests/ContractDemo.E2E/`](tests/ContractDemo.E2E) ([ADR 0018](docs/adr/0018-playwright-typescript.md)). With Node.js 22:

```bash
cd tests/ContractDemo.E2E
```

```bash
npm ci
```

```bash
npx playwright install chromium firefox
```

Settings are split by sensitivity:

- **Non-secret settings** live in committed files, one per environment: [`environments/<env>.json`](tests/ContractDemo.E2E/environments) holds the base URL and the build last deployed there. Choose one with `TEST_ENV` (default `local`). The deploy workflow rewrites the file after every successful deploy and commits it, so the tests always expect what the pipeline shipped ([ADR 0019](docs/adr/0019-record-deployments-in-environment-files.md), spec DEP-08).
- **Secrets** (the test-hooks key and the seed password) go in gitignored files, one per target, because each server has its own Key Vault and so its own values. `.env.local` is for the local stack; copy [`.env.example`](tests/ContractDemo.E2E/.env.example). `.env.dev`, `.env.qa` and `.env.prod` are filled from that server's Key Vault by [`scripts/e2e-secrets.sh`](scripts/e2e-secrets.sh); rerun it after a secret is rotated. A run reads only the file for its `TEST_ENV`. In the pipeline they come from each GitHub Environment's secrets.

```bash
scripts/e2e-secrets.sh dev
```

Run against the local compose stack, dev or QA:

```bash
npm run test:chromium
```

```bash
npm run test:dev
```

```bash
npm run test:qa
```

In the pipeline, [`test-environment.yml`](.github/workflows/test-environment.yml) runs the suite against QA after every promotion, in Chromium, Firefox and WebKit, and uploads the HTML report as an artifact. Prod has no test hooks, so the full suite can't run there; every prod promotion runs the Bruno smoke tests instead.

**Test report:** every QA run publishes one [Allure Report](https://allurereport.org) of the Bruno and Playwright results at **[iangchan.github.io/QAsample](https://iangchan.github.io/QAsample/)**: each test's steps and error, the screenshot Playwright takes when a UI test fails, and the history of earlier runs, with trends and the tests that keep needing a retry (flaky). History is carried from one published report to the next, with no storage of its own ([`tests/reporting/`](tests/reporting), [ADR 0026](docs/adr/0026-published-test-reports.md)). Because the repository is public, every report is scrubbed before it's uploaded: Playwright traces record typed passwords, the test-hooks key, cookies and tokens, so a script removes them all, scans again, and fails the run if anything is left (spec DEP-14).

The setup step resets the test data and signs in once per role (plus a second Approver and the Author + Approver); tests reuse those sessions. Sign-in is rate limited per IP, and a full run from one machine can reach the limit, so the sign-in helpers wait out a 429 and retry.

What the suite covers: sign-in and lockout, user administration, the dashboard, contract search and sorting, the whole contract lifecycle through the UI (every transition, separation of duties, approval thresholds, renewals), who is notified of what, the audit trail (what is recorded and by whom, who may read it, that nothing can change it, and that it never holds a password), every form's validation, the anti-forgery token on every form, accessibility (an axe-core scan of every page for WCAG 2.2 AA, plus keyboard use, visible focus and errors a screen reader announces), and phone-sized screens down to 375 px. Each field rule is checked as a user meets it and again on the server with the browser's checks bypassed, and the limits themselves are accepted.

Tests named `*.isolated.spec.ts` disturb anything else running against the same environment, so normal runs skip them: the sign-in rate-limit test uses up this machine's allowance for a minute, and the daily-job tests move the app's shared clock to check activation, expiring-soon notices, expiry and auto-renewal. Run them on their own:

```bash
TEST_ENV=dev npm run test:isolated
```

> **In practice:** the user-management tests were written by an AI assistant and passed, but review found they checked the seed data instead of the app, and covered one example instead of every role and status combination. See [case study 0004](docs/case-studies/0004-reviewing-ai-written-tests.md).
>
> Using the contract list by hand after its tests passed showed the status filter hid its selections and needed Ctrl/Shift, and date filters used a different format from the table. Both are now spec rules with tests. See [case study 0005](docs/case-studies/0005-status-filter-redesign-from-exploratory-testing.md).
>
> The AI-written lifecycle and notification tests passed, but had no form validation tests. A review asking "where's the test that the title is required?" led to validation tests for every form, which found five problems, including dates silently reinterpreted and errors reported in rounds. See [case study 0006](docs/case-studies/0006-ai-missed-form-validation-tests.md).

## API tests

The REST API has its own suite: a [Bruno](https://www.usebruno.com) collection in YAML in [`tests/api/`](tests/api), run with the Bruno CLI and independent of the Playwright project ([ADR 0011](docs/adr/0011-test-tooling.md)). Its 166 requests (159 run against dev and QA; 7 only against prod) check the API's own contract: status codes and problem details on every error (API-01, API-02), `If-Match` concurrency, who may see and do what, every lifecycle transition and the ones that must be refused, approval thresholds and separation of duties, the audit trail, notifications, and that there is no admin API. A security folder sends SQL injection payloads through every text input that reaches the database and checks they're treated as plain text, and also covers mass assignment, unsigned tokens and the security headers. Each request is named for the requirement it checks. With Node.js 22:

```bash
cd tests/api
```

```bash
npm ci
```

```bash
npm test
```

It reads the same secrets files as the Playwright suite, and `npm run test:dev` / `npm run test:qa` target the servers. Only requests tagged `smoke`, which change nothing and sign nobody in, run against prod. See [`tests/api/README.md`](tests/api/README.md). In the pipeline, [Test environment](.github/workflows/test-environment.yml) runs it before Playwright and the ZAP scan after every QA promotion, so the prod gate needs all three to pass. Every prod promotion runs the smoke requests against the new version before visitors are moved to it.

> **In practice:** the first AI-written API suite had 101 requests and no security tests: nothing tried injection, mass assignment or the OPS-07 headers. The developer's review asked for them. The 23 requests added found no injection, but did find one more case of a known error-format bug. See [case study 0008](docs/case-studies/0008-ai-missed-api-security-tests.md).
>
> Their first run against dev found a server misconfiguration: dev ran as ASP.NET's `Development` profile, which drops HSTS and shows stack traces on errors. QA and prod were correct. Dev now uses `Staging`, and Terraform rejects `Development` for any deployed environment. See [case study 0009](docs/case-studies/0009-security-tests-found-dev-misconfiguration.md).

## Load tests

[Apache JMeter](https://jmeter.apache.org) test plans in [`tests/load/`](tests/load) check two things against QA (spec §2, LT-01 and LT-02):

- **The contract list under load** (NFR-01): 50 users searching with no pause between requests, the heaviest load 50 users can make, for 5 minutes after a 1-minute ramp-up, over the 5,000-contract `large-dataset` scenario. Each request is one of ten real searches, and the users sign in as eight accounts across the roles. Target: 95% of requests answered in under 300 ms, and under 1% errors.
- **Simultaneous creates** (CT-01): 30 authors create a contract at the same moment, three times. Every create must succeed, and no two contracts may get the same reference number.

`tests/load/run.sh` first checks one sign-in and one create work, then seeds the data, warms the app up, runs both plans, resets the data afterwards and checks the results. It stops early if the first check or the warm-up fails. With Java and JMeter installed:

```bash
tests/load/run.sh qa
```

It reads the same secrets files as the Playwright suite, and leaves JMeter's HTML reports in `tests/load/results/`. In the pipeline, [Load test](.github/workflows/load-test.yml) runs it by hand or every Sunday, keeps the reports as an artifact, and writes the results to the job summary. Load tests aren't part of the prod gate and don't run on every change: a run takes about 10 minutes, needs QA to itself, and a slow result can come from the network or a waking database rather than the code. So they report, and a missed target turns the run red without blocking a release. Run one before a release, or after a change that could affect speed.

> **In practice:** the first runs, on 2026-12-20, found the system's limit. The contract list missed its target (p95 1.9 s against 300 ms) with no errors, handling about 45 requests a second whether 5 or 50 users were sending them. Azure's metrics showed QA's free-tier database at 100% processor while the app used 40% of its CPU. Simultaneous creates passed. See [case study 0012](docs/case-studies/0012-load-test-found-database-limit.md).

> **Follow-up:** on 2026-12-22 Query Store found the cause: the tenant filter's "no tenant, or this organization" stopped every list query from using its indexes, so each one read and sorted all 5,000 contracts. The filter also failed open: with no tenant, it showed every organization. 0.2.27 made it fail closed and added two indexes. QA then handled 35% more list requests, and most took half the time, but p95 only fell to 1.85 s: text search, which ordinary indexes can't help, now takes most of the database's processor. 0.2.27 shipped through Stage prod and Finish prod staging, including a switch back across its migration. See [case study 0014](docs/case-studies/0014-tenant-filter-and-a-staged-release.md).

## Security scan

An [OWASP ZAP](https://www.zaproxy.org) baseline scan checks the web UI's pages for security problems: missing or weak headers, cookies without the right flags, and information leaks such as stack traces or server versions (spec SEC-01, NFR-03). It's passive: ZAP crawls the site and inspects what comes back, and attacks nothing.

[`tests/security/zap-baseline.sh`](tests/security/zap-baseline.sh) signs in as `viewer1`, a read-only user, the way a browser does, so the scan reaches the pages behind sign-in as well as the public ones. Then it runs ZAP's official container for about a minute of crawling. The crawler submits no forms, and every action that changes data is a form post, so the scan changes nothing. With Docker or Podman installed:

```bash
tests/security/zap-baseline.sh qa
```

It reads the seed password from the same secrets file as the Playwright suite, and leaves ZAP's HTML and JSON reports in `tests/security/results/`, with any copy of the password or sign-in cookie removed. It runs last in every QA test run, so it's part of the prod gate: a high-risk finding fails the run, and so does a finding [`zap-rules.tsv`](tests/security/zap-rules.tsv) sets to FAIL, which keeps a fixed problem from coming back. Other medium and low findings are listed in the job summary as warnings, to fix or to ignore in `zap-rules.tsv` with a written reason.

> **In practice:** the first scan, on 2026-12-20, found no high or medium problems, and one low one: the anti-forgery cookie was sent without the `Secure` flag, which ASP.NET leaves off that cookie by default. Release 0.2.22 fixed it, QA's next test run confirmed it, and the scan now fails if it ever comes back. The API isn't scanned by ZAP: Bruno's security folder covers it.

A passive scan can't tell whether text saved by one user is safe to show to another, so a Playwright test covers that instead (spec SEC-02): [`tests/security/stored-xss.spec.ts`](tests/ContractDemo.E2E/tests/security/stored-xss.spec.ts) saves a contract whose title, counterparty and description contain script tags, an image with an `onerror` handler, a `javascript:` link and an SVG with `onload`. It then opens every page that shows that text: the contract's page, the list, the dashboard, the edit form and the admin audit log. Each payload is marked with a `data-xss` attribute, so the test fails if any of them becomes a real element on the page, or if any of its scripts runs, even if the content security policy would have blocked it.

## Metrics

The app sends its metrics to [Grafana Cloud](https://grafana.com/products/cloud/)'s free tier once a minute with [OpenTelemetry](https://opentelemetry.io) (spec OPS-04, [ADR 0023](docs/adr/0023-push-metrics-to-grafana-cloud.md)): HTTP requests and .NET runtime numbers, sign-ins, contract actions, and unique visitors per day. It pushes rather than serving a `/metrics` page, so nothing is public and nothing from outside wakes the app or its database. Every count is kept in memory; none queries the database.

**Unique visitors without IP addresses:** each visitor's address is turned into a fingerprint with a random key that exists only in memory and changes every day, so only the day's two counts (all visitors, and those signed in) leave the app. They're approximate: people share and change addresses.

Metrics are sent only from environments whose Terraform sets `metrics` (the stack's OTLP endpoint and instance id, from the OpenTelemetry tile in the Grafana Cloud portal). The token, which may only write metrics, is stored in that environment's Key Vault by hand, before the Terraform change is applied, so it never appears in Terraform or a command line:

```bash
read -rsp "Grafana token: " T; echo; printf %s "$T" | az keyvault secret set --vault-name <vault> --name grafana-metrics-token --file /dev/stdin --encoding utf-8 --query name -o tsv; unset T
```

To rotate it, store a new token the same way and restart the app (`az containerapp revision restart`).

**Dashboard:** [`monitoring/grafana/contractdemo-dashboard.json`](monitoring/grafana/contractdemo-dashboard.json) is kept in the repo, and Terraform puts it in Grafana's ContractDemo folder (see "Alerts"). It has rows for visitors, sign-ins, contract actions, requests (rate, p50/p95 response time, server errors, a per-route table) and the .NET runtime, with drop-downs for the data source and environment. Edit it in Grafana to try things, then export it to this file (Export → Export as JSON), commit and apply: the next apply replaces anything not in the file.

Two things to know when reading it:

- **A counter's first value is lost.** Grafana counts "how many in this period" from how much a counter rose, so the first value it sees of a new series has nothing to rise from. The app reports its own counters at 0 when it starts so their first real value counts, but ASP.NET creates each page's request counters at that page's first request, so the first request to each page after a restart isn't counted. On prod that's the first minute after a deploy; on dev and QA, which sleep when idle and start afresh on each wake, it's most of their traffic.
- **Sleeping apps send nothing.** Dev and QA scale to zero, so their graphs have gaps, and the "today" figures show the latest reading since midnight.

## Alerts

Prod is watched from Grafana Cloud (spec OPS-09, [ADR 0024](docs/adr/0024-alerts-and-uptime-check-in-grafana.md)), all managed by Terraform in [`infra/monitoring/`](infra/monitoring/main.tf):

- **Uptime check:** Grafana's Montreal and Ohio probes load prod's `/health/live` every 2 minutes, from outside Azure.
- **Alert rules,** emailed when they fire and when they resolve:

  | Alert | Fires when |
  |---|---|
  | Prod is down | Most probes fail for 4 minutes |
  | Prod is silent | No metrics from prod for 10 minutes (it sends every minute, visitors or not) |
  | Prod server errors | Any 5xx response in the last 10 minutes |
  | Prod is slow | p95 response time over 2 s for 10 minutes, with at least 20 requests per 10 minutes |
  | Prod sign-in guessing | Over 10 failed sign-ins on unknown names in 15 minutes |

- **Weekly report** (spec OPS-10): every Monday at 04:45 UTC, just before the demo reset, an email with prod's week: visitors (each day's unique visitors, added up, and the busiest day), how many signed in, sign-ins succeeded and failed, and contracts created and contract actions in all. It's a rule that "fires" only in that quarter hour, sent through its own contact point, which sends no "resolved" email.

- **Budget** (spec OPS-08): Azure emails the subscription's Owners when prod's resource group reaches 50%, 80% and 100% of $30 a month, or is forecast to go over. Set in [prod's Terraform](infra/envs/prod/main.tf) (`budget`).

Terraform needs two Grafana tokens, kept in this folder's own Key Vault (not an environment's, which the app can read) and read only while it runs, never saved in its state. The alert email address is kept there too, out of the public repo. Setting up from scratch:

1. Create the vault: `terraform -chdir=infra/monitoring apply -target=azurerm_role_assignment.tokens_officer`, and note `token_vault_name`.
2. In Grafana, make a service account with the Admin role (Administration → Users and access → Service accounts) and a token for it, and a Synthetic Monitoring access token (Testing & synthetics → Synthetics → Config). Store them as `grafana-terraform-token` and `grafana-synthetics-token` with the same `read -rsp` command as the metrics token, and the address as `alert-email`.
3. `terraform -chdir=infra/monitoring apply`.

## Repository layout

```text
src/
  ContractDemo.Domain/         business rules, no dependencies
  ContractDemo.Application/    use cases, permissions, audit, daily job
  ContractDemo.Infrastructure/ EF Core, migrations, Identity, clocks, seed data
  ContractDemo.Web/            MVC UI, REST API, health/version, test hooks
tests/
  ContractDemo.UnitTests/      Domain and Application unit tests
  ContractDemo.E2E/            UI end-to-end tests (Playwright TypeScript)
    environments/              per-environment settings and last deployment (DEP-08)
  api/                         API tests (Bruno collection, YAML)
  load/                        load tests (JMeter test plans, runner, results check)
  security/                    ZAP baseline scan of the web UI (runner, results check, rules)
  reporting/                   the published Allure report of the API and UI tests (ADR 0026)
docs/
  specification.md             requirements with IDs
  openapi.json                 the API description, checked against every image CI builds
  adr/                         architecture decision records
  case-studies/                real incidents the pipeline caught, with saved evidence
monitoring/
  grafana/                     the Grafana Cloud dashboard, as JSON (applied from infra/monitoring)
scripts/
  dotnet.sh                    run the .NET SDK in a container
  ci/smoke-check-image.sh      smoke check a built image (used by CI)
  ci/check-openapi.sh          compare a built image's API with docs/openapi.json, or update it
  ci/scrub-test-reports.py     remove secrets from test reports before they're uploaded (DEP-14)
  grant-sql-identities.sh      database users after an environment is created
  github-environment.sh        a GitHub Environment's variables and secrets, from Terraform and Key Vault
  e2e-secrets.sh               E2E secrets for a deployed environment, from its Key Vault
  release-history.sh           what ran where, from the deployment records
  release-notes.sh             the GitHub Release notes for what an environment runs
.github/
  workflows/                   CI, deploys and promotions, tests, releases, load tests and CodeQL
  dependabot.yml               weekly dependency updates
```

## How this was built

The specification and application code were drafted with an AI coding assistant (Claude Code) under my direction, and reviewed by me. The test automation and delivery pipeline are the focus of this portfolio. I built them with the same AI assistance, as a way to learn how to bring AI into my own areas of expertise: I set the direction and the quality bar, reviewed the changes, and made the decisions. The [case studies](docs/case-studies/) show where that worked and where the AI got things wrong.

## License

[MIT](LICENSE)
