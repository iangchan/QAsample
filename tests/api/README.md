# API tests (Bruno)

Functional tests for the REST API (spec §9.2), as a [Bruno](https://www.usebruno.com) collection
in YAML (OpenCollection). They run on their own, with no dependency on the Playwright suite. Open
this folder in the Bruno app to read or debug them; the CLI runs exactly the same files.

## Run

With Node.js 22, from this folder:

```bash
npm ci
npm test              # the local compose stack
npm run test:dev      # dev
npm run test:qa       # QA
npm run test:smoke:prod
```

`run.mjs` picks the environment, adds the secrets, chooses the tags and writes the reports to
`results/bruno-<env>.html` and `.xml` (JUnit). Extra arguments go to `bru run`, for example
`node run.mjs local contracts/lifecycle` to run one folder.

In the pipeline, `test-environment.yml` runs `node run.mjs qa` (or `dev`) before the Playwright
suite, with the secrets from the GitHub Environment, and keeps both reports as the run's
artifacts. On QA the results also go into the published Allure report (`../reporting/`). A
failure here fails the run, so the prod gate won't accept the build. Every prod deploy runs the
`smoke` requests against the new version before visitors are moved to it.

**Secrets** (the seed password and test-hooks key) come from the process environment, as in CI,
or from the same gitignored `tests/ContractDemo.E2E/.env.<env>` file the Playwright suite reads.
See that folder's `.env.example`, or fill it with `scripts/e2e-secrets.sh <env>`. They're passed
as overrides of the environment's secret variables, so Bruno masks them in its reports. Tokens
are fetched by the collection's script, never by a reported request, and the `Authorization` and
`X-Test-Key` headers are left out of the reports.

## Layout

| Folder | What it checks |
|---|---|
| `auth/` | AUTH-03 bearer tokens, AUTH-07 identical sign-in failures, RB-07 deactivated accounts |
| `no-admin-api/` | API-04: no user, role or audit-log endpoints, even for an Admin |
| `contracts/create/` | LC-01, CT-01 to CT-06 field rules, API-01/API-03 response format, who may create |
| `contracts/visibility/` | RB-04 drafts are 404 to everyone but the owner and Admins; SR-04 paging; SR-05 search |
| `contracts/edit-and-concurrency/` | CT-05 If-Match (428, 412), LC-15 editing, LC-12 delete, the audit of an edit |
| `contracts/lifecycle/` | Draft to Terminated, renewal, LC-13 refused transitions, the full audit trail |
| `contracts/two-approvals/` | BR-03 the 50,000.00 boundary, BR-04 two different Approvers, LC-07/LC-08 |
| `contracts/return-and-reject/` | LC-03, LC-05, BR-01 separation of duties, BR-05 rejection after an approval |
| `contracts/role-matrix/` | RB-03 the rest of the permission matrix (spec §3.2): at each status, every role that may not act tries each action (403, or 404 where it can't see the draft), then the history shows nothing changed |
| `notifications/` | Reviewers notified on submit; marking read; someone else's notification is 404 |
| `security/` | SQL injection through search, filters, ids, sign-in and stored text (tautologies, UNION, stacked queries, a time delay, LIKE wildcards); mass assignment; an unsigned (`alg: none`) token; non-JSON bodies (415); OPS-07 security headers |
| `smoke/` | OPS-02/OPS-03, TH-02 and DM-01 (prod only: no test hooks, and the demo accounts are listed), TH-03 (the hooks need their key) |

Every request is named for the requirement it checks. The collection-level test checks API-02
(problem details with a `code` and `traceId`) on every error response, wherever it comes from,
and that no error body shows a stack trace or SQL Server error.

The injection checks look at the outcome, not at the SQL: search results must literally contain
the search text, typed filters must reject it with 400, a `WAITFOR DELAY` must not slow the
response, and the contract holding SQL-looking text must still be there, unchanged, afterwards.
They are targeted checks, not a scanner. The OWASP ZAP baseline scan (SEC-01) scans the web UI,
not the API, so these are the API's only security tests.
Nothing here tests the AUTH-06 sign-in rate limit, because tripping it would block the rest of
the run (and any Playwright run on the same environment) for a minute.

## Rules for new requests

- **Make your own data.** A folder creates the contracts it needs, titled `API … {{runId}}`,
  and relies on nothing another folder or suite left behind. Don't reset data or move the
  clock: the suite shares environments with the Playwright tests.
- **Sign in by name.** Use bearer auth with `{{<user>Token}}`: `viewer`, `author`, `author2`,
  `reviewer`, `approver`, `approver2`, `authorApprover` or `admin` (users listed in
  `opencollection.yml`).
- **Pass values with `bru.setVar`**, which lasts for the run. `bru.setEnvVar` would write them
  into the environment files (Bruno 4 saves them to disk).
- **Tag `smoke`** only what changes nothing and signs nobody in: prod runs only those. Tag
  `prod-only` what is only true in prod.
