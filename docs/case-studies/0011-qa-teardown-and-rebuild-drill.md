# Case study 0011: tearing QA down and rebuilding it from code

> **Date:** 2026-12-19 to 20 · **Status:** passed after three fixes. QA was deleted completely and rebuilt from Terraform, and the full QA test run passed on the rebuilt environment. Getting there found two problems the rebuild exposed and one the pipeline can't recover from on its own
> **Evidence:** [QA before](evidence/0011/qa-before.txt) and [after](evidence/0011/qa-after.txt) · [terraform destroy](evidence/0011/terraform-destroy.log) and [apply](evidence/0011/terraform-apply.log) · [failed deploy, run 50557236182](https://github.com/iangchan/QAsample/actions/runs/50557236182) ([log excerpt](evidence/0011/promote-qa-50557236182-failed.log), [Azure's system log](evidence/0011/qa-system-log-image-pull.jsonl)) · [Bruno's 401s, run 50560163603](https://github.com/iangchan/QAsample/actions/runs/50560163603) ([log excerpt](evidence/0011/test-environment-50560163603-401.log)) · [passing test run, run 50563770144](https://github.com/iangchan/QAsample/actions/runs/50563770144) ([log excerpt](evidence/0011/test-environment-50563770144-passed.log))

## Summary

"The infrastructure is code" is a claim, and the way to test it is to delete an environment and build it again from that code. Until this drill, QA had only ever been changed in place, so nothing proved that the code could still produce a working QA from nothing.

So I deleted all of QA: the database, the Key Vault and its secrets, the container app and its environment, the identities and the resource group. Then I rebuilt it with `terraform apply`, did the manual steps, and promoted the same build QA had been running (0.2.21) through the normal pipeline.

**The rebuild itself worked:** Terraform recreated all 22 resources in under 5 minutes, and the manual steps took about a minute. **Getting QA green took 1 hour 53 minutes** from the start of the delete, though, because the rebuild found three problems:

1. **The image couldn't be pulled.** The container app still signed in to the registry with a token, and the rebuilt Key Vault only had the placeholder. The registry refused the pull, even though the image is public.
2. **A failed revision didn't recover after the fix.** Redeploying the same image reused the broken revision, so the second deploy failed too. A new revision had to be made by hand.
3. **The API tests assumed data that a new database doesn't have.** Bruno ran first and every sign-in got a 401: the demo users only existed on the old QA because earlier Playwright runs had created them.

None of these could have been found by changing QA in place. All three are fixed or worked around, and dev and prod got the registry fix too. With those fixes, the next teardown and rebuild should take **about 50 minutes** to green tests, most of it waiting on Azure's delete and the test run (see [How long the next one should take](#how-long-the-next-one-should-take)).

## Before the drill

Preparing for the drill found three things worth fixing first.

- **Drift.** `terraform plan` on QA showed one change: the container app lacked the `Demo__Enabled` setting, which was added to the shared module after QA was last applied. Harmless (it defaults to off), and the rebuild would remove it anyway.
- **A hard-coded address.** The Bruno tests had each environment's address typed into their environment files. A rebuilt QA gets a new address, so Bruno would have tested an address that no longer existed. The runner now reads the address from the deployment record, as the Playwright tests already did (commit `cddfbd4`).
- **A private image.** The container image on GHCR was still private, although the repository was public. Before making it public, I scanned all 17 tagged images for secrets with Trivy: none found. Scanning the working copy of the repository did find something: the bootstrap's local Terraform state (never committed) held the state storage account's access keys. Both keys were rotated, the file was locked down to its owner, and the bootstrap now says so (commit `911687e`).

The image was made public before the drill. Its registry sign-in was left in place on purpose, to see what a rebuilt environment would do with it.

## What happened

| When (UTC) | Event |
|---|---|
| 23:32:47 | QA runs 0.2.21 at `ambitiousground-878873ec…`. Snapshot taken |
| 23:34:09 | `terraform destroy` starts: 22 resources |
| about 23:58:09 | Destroy complete. The Container Apps environment took **22 minutes**; everything else took seconds. The resource group is gone, and the Key Vault is purged, not just soft-deleted |
| 23:58:39 | `terraform apply` starts |
| about 00:03:25 | Apply complete: 22 resources. New suffix `alf6`, new address `yellowocean-d9fb981c…`, new identities. The slowest parts: Key Vault 2m28s, Container Apps environment 1m34s, SQL server 1m19s |
| 00:03:33 | Manual step 1: grant the app's and the deploy's identities access to the new database. First attempt |
| 00:04:13 | Manual step 2: set QA's GitHub variables (new identity and server name) and secrets (new seed password and test-hooks key) |
| 00:04:36 | Promote to QA, run 50557236182 |
| 00:06:23 | Migrations applied to the empty database, first attempt. The image update is accepted |
| 00:07:21 | Azure's system log: `ImagePullUnauthorized`, already the fourth attempt. It keeps retrying |
| 00:16:48 | **Deploy fails:** `/version` never reported the expected commit. Nothing is recorded and the tests don't start |
| about 00:18 | Diagnosed. The registry sign-in is removed from the module and applied to QA: 1 change, 1 deletion |
| 00:19:53 | Promote to QA again, run 50558658298 |
| 00:31:42 | **Fails again.** The broken revision is still `ActivationFailed`. A restart doesn't help |
| 00:32:44 | A new revision of the same image, made by hand (`--drill-retry`). It pulls anonymously and starts in 3 seconds |
| 00:33:47 | Promote to QA a third time, run 50559974319. Deploy, record and test start all pass in 2 minutes |
| 00:36:08 | **The test run fails:** Bruno's first sign-in gets 401. 112 of 125 requests fail |
| | Diagnosed: the database has no users. The Bruno runner now resets the data first (commit `aaecaaf`). Locally, 125 of 125 pass |
| 01:14:28 | QA's test run again, run 50563770144 |
| 01:16:30 | Bruno: 125 of 125 requests pass |
| 01:27:22 | **Green.** Playwright: 644 of 644 pass in three browsers (two WebKit tests passed on retry) |

| Measure | Time |
|---|---|
| `terraform destroy` | about 24 min (22 of them the Container Apps environment) |
| `terraform apply` | about 4¾ min |
| Manual steps (grants, GitHub settings) | about 1 min, scripted |
| Promote, once the problems were fixed | 2 min |
| QA's test run | 13 min |
| **Start of the delete to green tests** | **1 h 53 min** |

## How long the next one should take

With the three fixes in place, none of the drill's detours should happen again. This estimate adds up the steps that worked, using the times measured in this drill and in the rollback drill ([case study 0010](0010-prod-rollback-drill.md)). It hasn't been confirmed by a second run.

| Step | Estimate | Based on |
|---|---|---|
| `terraform destroy` | 24 min | Measured. 22 of it is Azure deleting the Container Apps environment |
| `terraform apply` | 5 min | Measured: 4m46s |
| Manual steps: database grants, then QA's GitHub variables and secrets | 1 min | Measured: 37 s and 17 s, scripted |
| Promote to QA: find the digest, deploy, record, start the tests | 4–5 min | Finding the digest took about 1 min each time. A deploy that starts a new revision took 2m48s in the rollback drill, including a 30-second wait for the sleeping database |
| QA's test run: reset, Bruno, Playwright | 13 min | Measured: 12m54s, including the two retried WebKit tests |
| A person starting each step and checking it | 2–5 min | Not measured |
| **Total, start of the delete to green tests** | **about 50 min** (45–60) | |
| From the start of the apply | about 25 min | |

Of the 50 minutes, a person is busy for about 5. The rest is waiting on Azure and the tests.

What could change it:

- **The 22-minute delete was measured once.** It's Azure's time, not ours, and it may vary; it's also the largest single step. Skipping the delete (rebuilding into a new resource group) would save it, but then it wouldn't be the same drill.
- **The free-tier database sleeps.** Each step that reaches it first may wait 30 seconds or more while it resumes.
- **GitHub's runners queue.** Each workflow usually starts within seconds, but not always.
- **The manual steps ran from scripts outside the repository.** Without them, the grants and the GitHub settings would probably take a person 10–15 minutes by hand (a guess, not measured), and they're easy to get wrong. That's one of the follow-ups below.

## The three findings

### 1. The registry refused a bad password for a public image

The container app and the scheduled jobs signed in to GHCR with a token kept in Key Vault ([ADR 0006](../adr/0006-use-ghcr.md)). Terraform creates that secret with a placeholder, and a person replaces it by hand, so the real token never appears in code or Terraform state. Dev, QA and prod each had the real token, set long ago. The rebuilt vault only had the placeholder.

The image is public, so I expected one of two things: Azure ignores the bad password, or the pull fails. It failed. Every attempt in Azure's system log reads `ImagePullUnauthorized`: GHCR rejects bad credentials even for an image anyone can pull anonymously.

The deploy caught it, as it should: it waits for `/version` to report the commit it deployed, and after 10 minutes it failed the run, recorded nothing and started no tests. QA was left with a revision that never started.

**Fix:** the registry sign-in, the Key Vault secret and the variable for the GitHub user name are gone from the module (commit `c35cffb`). Every environment now pulls the public image anonymously. Applied to QA during the drill, and to dev and prod after the tests passed. Dev got a new revision, which pulled anonymously. Prod's app wasn't restarted, so I started prod's daily job by hand to prove a pull there: it pulled and ran.

The sign-in was always meant to go once the image was public. What the drill showed is that leaving it in place wasn't harmless: it worked only because of a token set by hand, and would have broken the next time any environment was rebuilt or the token expired.

### 2. A failed revision doesn't recover by itself

After the fix, I ran the promotion again. It failed the same way. Azure doesn't create a new revision when nothing in the app's template changes, and the deploy sets the same image digest, so there was nothing new to start. The broken revision stayed deactivated, and a restart didn't help.

What worked was a new revision by hand: the same image with a new revision name. It pulled anonymously, started in 3 seconds, and the third promotion passed.

**Not fixed:** the deploy could always create a new revision, for example named after the workflow run, so a retry never depends on the state a failed deploy left behind. That's a pipeline change worth making; it's listed below.

### 3. The API tests depended on the UI tests

QA's test run starts with Bruno and then runs Playwright. Playwright's setup resets the database to the baseline seed data, which creates the demo users. Bruno doesn't reset anything: it signed in as users that existed only because an earlier Playwright run had created them. A brand-new database has no users, and QA doesn't seed on startup, so every Bruno sign-in got 401.

Moving Bruno after Playwright would have hidden this, but Bruno would then have tested whatever data the last UI test left behind. Instead the Bruno runner now calls the same reset first (`tests/api/run.mjs`), in dev, QA and local; prod has no test hooks and keeps its demo data. Each suite now starts from data it knows, whatever ran before.

## What a rebuild changes

| New | Kept |
|---|---|
| The address: the deploy records it, and both test suites read it from the record | The resource names that don't include the suffix (resource group, container app, identities) |
| The SQL server and Key Vault names (a new random suffix) | The build: the same 0.2.21 image digest |
| The identities, so the GitHub variables and the database grants had to be redone | Dev, prod and the shared Terraform state |
| The generated secrets (seed password, test-hooks key, JWT signing key), copied to GitHub | The deployment record's history: the rebuild shows as a new record commit |
| All data: QA's test data is created by the tests | |

## What this demonstrates

- **The infrastructure code works from nothing.** 22 resources, deleted and recreated, with no edits to the code to make the rebuild work.
- **The pipeline's own checks caught the failures.** The broken deploy didn't record a release or start tests, and the test run blocked a QA that couldn't sign anyone in.
- **A rebuild finds what in-place changes hide.** A hand-set token, a revision that can't be retried and a test that relied on another suite's leftovers all worked fine until QA was new.
- **Fixes go back into code.** The registry fix and the test fix are both committed, and the registry fix is applied everywhere, not just to QA.

## Gaps and follow-ups

- **A deploy can't retry over a failed revision** (finding 2). Done 2026-12-20: every deploy now creates a new revision named after its run (`<app>--run-<run id>-<attempt>`), and the check waits for that revision to answer (DEP-04).
- **The manual steps are scratch scripts.** Granting the identities database access and copying the settings to GitHub worked first time, but they ran from scripts outside the repository. Done 2026-12-20: they're [`scripts/grant-sql-identities.sh`](../../scripts/grant-sql-identities.sh) and [`scripts/github-environment.sh`](../../scripts/github-environment.sh), with the steps in the README, and both were rerun on QA.
- **The Container Apps environment takes 22 minutes to delete.** Most of the delete. Nothing to fix, but worth knowing before rebuilding prod.
- **Two WebKit tests were flaky** on the passing run: one didn't find the form's title field within 5 seconds, and the other read the search results before the filters had applied. Both passed on retry. They weren't related to the rebuild: both tests read the page before a form submission had finished loading the next one. Fixed 2026-12-20 by waiting for the new page's address first.
- **Not tested: prod.** This drill rebuilt QA. Rebuilding prod would also lose its demo data (the weekly demo reset recreates it) and change its public address, which the landing page reads from prod's deployment record.
