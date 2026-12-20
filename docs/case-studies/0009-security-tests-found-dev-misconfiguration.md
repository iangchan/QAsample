# Case study 0009: the security tests found a misconfigured server

> **Date:** 2026-12-17 · **Status:** fixed and verified on dev (`310f563`, applied with Terraform); QA and prod were already correct
> **Evidence:** [first run against dev (excerpt)](evidence/0009/bruno-dev-before-fix-excerpt.txt) · [response headers from every environment](evidence/0009/response-headers.txt) · [full run after the fix](evidence/0009/bruno-dev-after-fix.log) · [dev's logs while it ran as Development](evidence/0009/dev-logs-development-period.txt)

## Summary

The Bruno security tests added in [case study 0008](0008-ai-missed-api-security-tests.md) had only been run against the local stack. Their first run against a deployed environment, dev, failed one check: **dev sent no HSTS header**, which OPS-07 requires on every response. QA and prod did send it.

The application code was fine. The cause was dev's configuration: since dev was first created, its Terraform had set `ASPNETCORE_ENVIRONMENT=Development`. ASP.NET leaves HSTS out in Development on purpose, and also shows its **developer exception page**, with stack traces, to anyone who causes a server error. So a public URL had been running with settings meant for a developer's own machine ever since dev was first deployed.

The check had been written correctly from the start. It could only fail against a deployed environment, and it had never been run against one.

## What happened

| Step | What happened |
|---|---|
| 2026-12-09 | Dev's Terraform sets `ASPNETCORE_ENVIRONMENT=Development`. The only requirement was "not Production", so test hooks can register (TH-01), and Development was the obvious other name |
| 2026-12-14 | QA is added and given `Staging`, specifically to avoid the developer exception page. Dev's file gets a comment noting the difference, but dev isn't changed, and no one connects Development to HSTS |
| 2026-12-17 | The Bruno security folder is written, including an OPS-07 check that expects HSTS when the URL is `https://`. It runs against `http://localhost:8080`, where that check is skipped, and passes |
| Dev deploy | The API-02 fix reaches dev as 0.2.17. Bruno is run against dev to confirm it |
| First run against dev | **123/124 requests pass.** Every API-02 and injection check passes; `security/21-security-headers` fails: `HSTS is set over HTTPS: expected undefined to match /max-age=\d+/` |
| Diagnosis | `curl -D` shows HSTS on QA and prod but not dev. [`Program.cs`](../../src/ContractDemo.Web/Program.cs) calls `UseHsts()` only when the environment isn't Development, and dev's Terraform says `Development` |
| Fix | Dev moves to the `Staging` profile, like QA. Terraform now rejects `Development` for any deployed environment. The developer runs `terraform apply` |
| After the fix | Dev sends `strict-transport-security: max-age=2592000`. **124/124 requests, 184/184 tests, 225/225 assertions** |

## Why ASP.NET skips HSTS in Development

The developer asked why this would ever be skipped, and the answer explains how the mistake happened.

In ASP.NET Core, **Development means a developer's own machine**, not "the dev environment". Browsers remember HSTS by host name, not by port. If an app on `http://localhost:5000` sent HSTS, the browser would force HTTPS for every `localhost` site for the next 30 days, breaking unrelated projects, and removing the header from the app wouldn't undo it. That's why the standard template only calls `UseHsts()` outside Development, and why the middleware skips `localhost` anyway.

None of that applies to a public Azure host name that only ever serves HTTPS. Dev borrowed the name of a local-machine profile, and with it the defaults for a local machine.

## Why it wasn't caught earlier

- **The only check could only fail in a deployed environment.** The HSTS test runs only for `https://` URLs, which is correct: local runs are plain HTTP, and HSTS over HTTP means nothing. But the suite had only ever run locally.
- **Bruno doesn't run in the pipeline.** Playwright runs against QA after every promotion (and against dev by hand), but it checks behaviour, not headers. The image smoke check in CI runs as Production over HTTP. So nothing in the pipeline ever looked at a deployed environment's headers.
- **The settings split into two names.** QA's Terraform made the right choice, Staging, for the right reason, the developer exception page. That reasoning was written into a comment in dev's file instead of being applied to dev. The risk was noticed, but only one of its two effects was, and it was left as a known difference.
- **"Not Production" was treated as the only question.** Dev's setting was chosen to answer one question, "can test hooks register?". `ASPNETCORE_ENVIRONMENT` controls more than that.

## The fix

The developer chose between two fixes:

1. **Treat `ASPNETCORE_ENVIRONMENT` as a behaviour profile (chosen).** `Development` is for a developer's machine only, `Staging` is any deployed environment that isn't prod, and `Production` is prod. Dev moves to Staging. The environment's actual name (`dev`, `qa`, `prod`) is already a separate setting, which `/version` reports.
2. **Send HSTS in every environment.** This fixes the header but leaves the developer exception page on in dev, and it changes a safe default for local work.

The developer also asked whether "Staging" was the right name, since pipelines often run dev → QA → staging → prod. The app only ever asks two questions of the name, "is this Production?" and "is this Development?", so here it means "deployed, but not prod". [Spec §10.1](../specification.md) now says so, and the Terraform variable's description explains all three profiles. A future real staging server would run the same profile.

The guardrail matters more than the one-line fix. The environment module's validation now allows only `Staging` and `Production`, and its error message says why: Development turns off HSTS and shows stack traces. A new environment can't repeat this by copying the wrong example.

## Outcome

- Dev sends HSTS, and stops showing stack traces on errors. Verified with `curl` and the full Bruno suite (evidence above).
- QA (Staging) and prod (Production) were checked and were already correct.
- **No stack traces were shown.** Whether anyone saw the developer exception page on dev while it was on was first left open. Dev's logs were searched on 2026-12-20 ([evidence](evidence/0009/dev-logs-development-period.txt)). They cover the whole time dev ran as Development, from its first app start on 2026-12-11 to the fix on 2026-12-18. In that time the app logged no unhandled request exception, which is what the page logs whenever it's shown. The only errors were the database waking up from auto-pause. The collection's "no stack trace" check passed only because no request caused a server error, and the logs show none did.

## What this demonstrates

- **Run the tests where the risk is.** Some checks can only fail in a deployed environment: TLS, HSTS, real proxies, real configuration. A suite that's green locally says nothing about them.
- **Write conditional checks that report when they're skipped.** The HSTS check skipped itself silently on HTTP. That was right for local runs, but it made "passed" and "didn't apply" look the same. Saying "skipped: not HTTPS" would make clear that a local run never covered it.
- **Config names carry defaults.** `Development` looked like a label for the dev server. It's a profile with security consequences, and nobody reading the Terraform could see them.
- **Turn a known difference into a rule.** QA's comment recorded why Development was risky. A validation rule now enforces it, so the reasoning can't be applied to one environment and forgotten for the next.

## Gaps and follow-ups

- **Bruno still isn't in the pipeline.** This was found because someone ran it by hand after a deploy. Running the `smoke` requests (which include the headers check) after every deploy, including prod, would catch the next one automatically.
- **The HSTS check should say when it's skipped**, as described above.
- ~~**Dev's logs weren't checked** for developer exception pages served while it ran as Development.~~ Done 2026-12-20: none were served (see Outcome).
