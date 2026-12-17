# Case study 0008: the security tests an AI didn't write

> **Date:** 2026-12-17 · **Status:** tests added and passing locally; API-02 fix committed with them. Not yet deployed
> **Evidence:** [security folder, first run (before the fix)](evidence/0008/bruno-security-before-fix.log) · [full suite after the fix](evidence/0008/bruno-full-after-fix.log) · the requests, under [tests/api/security](../../tests/api/security)

## Summary

An AI coding assistant (Claude Code) was asked to build the REST API test suite in Bruno. It wrote 101 requests covering status codes, problem details, `If-Match` concurrency, who may see and do what, every lifecycle transition, approval rules, the audit trail, notifications and the absence of an admin API. They found two real bugs in the API's error format (API-02), and the assistant reported the suite as complete and ready for review.

The developer reviewed it and found the tests "fairly complete", then asked for what wasn't there: **security and SQL injection tests**. There were none. The suite never sent a hostile input. No request tried injection, no request set fields the server owns, and nothing checked the security headers the spec requires (OPS-07). That last one has a requirement ID, and no test anywhere in the project, unit, E2E or API, checked it.

This is the same failure as [case study 0006](0006-ai-missed-form-validation-tests.md), four days later, by the same assistant, in a repository where 0006 is written down. The lesson recorded there ("review AI-written tests for what's missing") didn't stop it happening again. The developer's review did.

## What happened

| Step | What happened |
|---|---|
| Request | Build the Bruno API tests, "run against the local stack, and then I'll review the tests after" |
| AI writes the suite | 101 requests in 9 folders, each named for the spec requirement it checks. 87 pass; 14 fail on two API-02 bugs (wrong content type on some errors, no `code` on others) |
| AI reports done | The report lists the folders and the two bugs, and asks whether to fix them after the review |
| Developer review | "The tests are fairly complete, but let's also add security/sql injection tests as well" |
| AI writes a security folder | 23 requests, plus a collection-wide check that no error shows a stack trace or SQL error |
| First run of the folder | Every security check passes. 7 requests fail, all on API-02, including a case the first suite never reached: the 415 for a non-JSON body |
| AI fixes API-02 | Framework errors get a `code`; problem details returned by the controllers get `application/problem+json` |
| Final run | **124/124 requests, 183/183 tests, 225/225 assertions.** Playwright: 424 passed, 2 skipped (Chromium and Firefox) |

## Why the tests were missed

- **The suite was built from the spec's requirement IDs, and the spec has no injection requirement.** Every request was named for a rule (`LC-02 …`, `API-04 …`). That keeps the report readable, but it also meant the assistant tested what the spec states and nothing else. The spec says what the API must do. It doesn't say "search text must not become SQL", because that's assumed. Testing by requirement ID doesn't catch an assumption nobody wrote down.
- **Authorization looked like security coverage.** The first suite already had security-flavoured tests: missing, malformed and forged tokens, drafts that are 404 to non-owners, someone else's notification, no admin endpoints. Those check *who* may do something. None of them check *what* a caller can send. With the first kind present, the second kind's absence was easy to miss.
- **A requirement with an ID was missed too.** OPS-07 (security headers on all responses) is in the spec. The suite was organised by API behaviour, and OPS-07 sits under operations, so the assistant never looked there.
- **A green run hides missing tests.** As in 0004 and 0006: nothing fails for a test that doesn't exist.
- **A written lesson didn't transfer.** Case study 0006 ends with "review AI-written tests for what's missing". It was in the repo, and the assistant still produced a suite with a whole category missing. A document doesn't change how the next piece of work is done unless someone uses it as a checklist.

## What the security folder checks

The checks look at outcomes, not at the SQL. The aim is to show the input was treated as data, without depending on how the query is built.

| Attack | Through | Passes when |
|---|---|---|
| Tautology `' OR '1'='1`, comment-out `' OR 1=1 --`, `UNION SELECT … sys.tables`, stacked `'; DROP TABLE Contracts; --` | Search text, counterparty filter, owner filter | Every result literally contains the text (so it matched nothing extra); the owner filter matches nobody |
| Time-based blind `'; WAITFOR DELAY '0:0:5' --` | Search text | The response takes under 3 seconds |
| LIKE wildcards `%`, `_`, `[a-z]` | Search text | Results contain the character literally, so it wasn't treated as a wildcard |
| SQL in typed inputs | Value, date, status, page and sort filters | 400 `validation.failed`, with each field named |
| SQL in the route | Contract id, alone and appended to a real id | 404 |
| Login bypass `admin1'--` / `' OR '1'='1` | Sign-in | 401 `auth.invalid_credentials`, same as any wrong password |
| Stored payload: `Robert'); DROP TABLE Contracts;--`, `<script>`, quotes, `/* */` | Title, description, counterparty | Saved and returned byte for byte; found by an exact search; still there and unchanged after every other attack |
| Mass assignment (OWASP API3) | Create with `id`, `status: Active`, `ownerId`, `referenceNumber`, `approvalRound`, `allowedActions` | A new draft, owned by the caller, with a server-issued reference |
| Unsigned token (`alg: none`) with genuine claims | Any endpoint | 401 |
| Body sent as `text/plain` | Create | 415 |
| OPS-07 headers | An API response (tagged `smoke`, so it runs on prod too) | nosniff, `X-Frame-Options: DENY`, strict referrer policy, CSP with `frame-ancestors 'none'`; HSTS over HTTPS |
| Information leak | Every error response in the collection | No stack trace, SQL Server error or source line |

The folder creates two drafts and deletes them again, so it leaves nothing behind on a shared environment.

## Outcome

**No injection vulnerability was found.** Entity Framework sends every value as a parameter and escapes LIKE wildcards in `Contains` and `StartsWith`. The one raw SQL statement in the app (the reference-number counter) uses an interpolated `SqlQuery`, which EF also turns into parameters. The tests are evidence of that now, rather than an assumption about the framework.

**They did find another case of a known bug.** A body that isn't JSON got a 415 labelled `application/json`, the same API-02 defect as the token 401 and the 428. The first suite never sent a wrong content type, so it never saw this case. The fix covers all of them:

- [`ProblemContentTypeAttribute`](../../src/ContractDemo.Web/Infrastructure/ErrorHandling.cs) runs after `[Produces("application/json")]` and relabels any problem details result as `application/problem+json`.
- The problem-details customiser in [`Program.cs`](../../src/ContractDemo.Web/Program.cs) gives framework errors a code: `auth.unauthenticated`, `resource.not_found`, `request.unsupported_media_type` and so on.

Spec v0.31 writes both rules into API-02.

The assistant also got one thing wrong while writing this up. Its first draft of the tests README said the OWASP ZAP baseline scan "covers the web UI". The scan is in the spec (NFR-03) but hasn't been built. The assistant caught the claim by searching the workflows before committing and corrected it. Claims about what *other* checks cover need the same verification as the tests themselves.

## What this demonstrates

- **Requirement-driven tests need a threat-driven pass.** Naming every test after a spec ID makes gaps in the tests visible. It doesn't make gaps in the spec visible. A separate pass that starts from "what would an attacker send?" (the OWASP API Top 10 is a ready-made list) is what finds the missing category.
- **Who and what are different questions.** Authorization tests (who may call this) and input tests (what may be sent) need separate coverage. Having one doesn't mean having the other.
- **"No vulnerabilities found" is a result.** The security tests found no injection, and that's still worth having. It turns "the ORM handles it" into a checked fact, and it will fail if someone later adds raw SQL or a hand-built filter.
- **A lesson needs a mechanism.** 0006's conclusion was right, but having it written down didn't change the next piece of work. The developer's review did. Next time, that review should use a checklist: a "missing categories" list (validation, security, accessibility, concurrency) that every new suite is checked against before it's called done.

## Gaps and follow-ups

- **The UI isn't tested for stored XSS.** The API returns `<script>` as JSON text, which is correct. Nothing yet checks that the web UI renders a title like that as text. A Playwright test should create one and assert it shows literally and runs nothing.
- **No scanner.** These are targeted checks, not a scan. The OWASP ZAP baseline scan (NFR-03) is still to be built.
- **The sign-in rate limit (AUTH-06) has no API test.** Tripping it would block the rest of the run, and any Playwright run on the same environment, for a minute. Playwright covers it in an isolated spec.
- **Bruno isn't in the pipeline yet.** Until `test-environment.yml` runs it, these checks only run when someone runs them.
