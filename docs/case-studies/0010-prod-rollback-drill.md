# Case study 0010: a planned rollback drill on prod

> **Date:** 2026-12-19 · **Status:** passed. Prod rolled back to the previous build and forward again, and the guard rail refused a build prod had never run
> **Evidence:** [refused rollback, run 50536595224](https://github.com/iangchan/QAsample/actions/runs/50536595224) ([log excerpt](evidence/0010/promote-prod-50536595224-refused.log), [screenshot](evidence/0010/guard-rail-refused-summary.png)) · [rollback, run 50536665147](https://github.com/iangchan/QAsample/actions/runs/50536665147) ([log excerpt](evidence/0010/promote-prod-50536665147-rollback.log), [screenshot](evidence/0010/rollback-run-summary.png)) · [roll-forward, run 50540177359](https://github.com/iangchan/QAsample/actions/runs/50540177359) ([log excerpt](evidence/0010/promote-prod-50540177359-roll-forward.log), [screenshot](evidence/0010/roll-forward-run-summary.png)) · [timeline and prod's state](evidence/0010/prod-state-during-drill.txt) · landing page [during](evidence/0010/landing-page-status-during.png) and [after](evidence/0010/landing-page-status-after.png)

## Summary

Rolling back is what you do when a release goes wrong, which is the worst time to find out the rollback doesn't work. The pipeline could roll prod back to any build prod had run before ([DEP-06](../specification.md)), but it had never been used. So I ran it as a planned drill on a quiet afternoon, with nothing broken, and checked three things:

1. **The guard rail.** A "rollback" to a build that passed QA but never ran in prod must be refused. Otherwise rollback would be a way around the QA test gate.
2. **The rollback.** Prod goes back to the previous build and every check passes, with no change to the database.
3. **The roll-forward.** Prod returns to the current build through the normal promotion path.

All three worked. Once the rollback was approved, prod was back on the old build, verified and smoke-tested, in **3½ minutes**. The slow part was the person: the approval took 22 minutes, because I was capturing evidence in between. The drill also found two places where the records don't make a rollback obvious (see [Gaps and follow-ups](#gaps-and-follow-ups)).

## Why a drill, and why these builds

| Build | Commit | Role in the drill |
|---|---|---|
| 0.2.21 | `6427764` | What prod was running. Passed QA's tests (run 50533545507) |
| 0.2.19 | `8bcb9bd` | Passed QA, but never promoted to prod: the guard-rail case |
| 0.2.18 | `34670c4` | What prod ran before 0.2.21: the rollback target |

0.2.18 and 0.2.21 differ in three small code changes (CodeQL fixes) and two dependency updates, and **no database migrations**. That's what a safe drill looks like: the old build fits the current schema exactly. In a real rollback the schema would usually be newer than the old build expects, which is why migrations must stay backward compatible ([DB-03](../specification.md)). The drill doesn't test that part.

Prod is a public demo with fictional data, so running the drill on the real environment cost nothing but a few minutes on an older build. A drill on QA would have proven less: QA has no reviewer, and the rule that a rollback target must have run before exists only in the prod workflow.

## What happened

| When (UTC) | Event |
|---|---|
| 20:33:39 | Prod runs 0.2.21 (revision `--0000005`), `/health/ready` returns 200 |
| 20:34:43 | **Guard rail:** Promote to prod started with digest `sha256:a6520f25…` (0.2.19) |
| 20:34:49 | Refused: *"…has never run in prod, so it can't be a rollback target. To ship a new build, promote it through QA."* Deploy and smoke tests skipped, no approval requested. 9 seconds in total |
| 20:35:21 | **Rollback:** Promote to prod started with digest `sha256:e2dcc41d…` (0.2.18) |
| 20:35:34 | The digest is found in prod's deployment history (record commit `0c78bff`). QA's test gate is skipped, as it should be for a rollback: that build already ran in prod |
| 20:35:50 | The deploy job waits for the `prod` reviewer ([DEP-11](../specification.md)) |
| 20:58:08 | Approved. The deploy starts |
| 20:58:41 | Migrations: the free-tier database was asleep (error 40613). The step retries after 30 seconds |
| 20:59:12 | Migrations applied: nothing new to apply |
| 21:00:14 | Prod's `/version` reports commit `34670c4` (0.2.18), revision `--0000006` |
| 21:00:53 | Both scheduled jobs (the weekly demo reset and the daily job) moved to the 0.2.18 image |
| 21:01:02 | Prod's deployment record (`prod.json`) records 0.2.18; the landing page's status strip shows it |
| 21:01:36 | Smoke tests pass on prod: 14 requests, 28 tests, 17 assertions |
| 21:10:48 | **Roll-forward:** Promote to prod started with no digest, so it promotes what QA runs |
| 21:11:04 | The gate finds QA's passing test run for 0.2.21 and lets it through |
| 21:22:48 | Approved. The deploy starts (the database was awake this time: no retry) |
| 21:24:11 | `/version` reports `6427764` (0.2.21), revision `--0000007` |
| 21:25:32 | Smoke tests pass. Prod is back where it started |

| Measure | Rollback | Roll-forward |
|---|---|---|
| Checks before asking for approval | 13 s | 21 s |
| Waiting for a person | 22 min 34 s | 11 min 39 s |
| Approval to passing smoke tests | **3 min 28 s** | **2 min 44 s** |

## The guard rail

Rollback skips QA's test gate, because the build has already run in prod. That makes the digest input a possible back door: type in any digest, call it a rollback, and skip the tests. The rule that closes it is that a rollback target must appear in the git history of prod's own deployment record, which only a successful prod deploy writes.

0.2.19 is the most convincing test of that rule: it's a real, published build that passed QA, so nothing about it looks suspicious except that prod never ran it. The workflow refused it in its first step, before the gate, before the approval and before any Azure sign-in. To ship 0.2.19 you would have to promote it through QA and the test gate like any other build.

## What a rollback changes, and what it doesn't

| Changed | Unchanged |
|---|---|
| The container app's image (a new revision) | The database and its schema |
| Both scheduled jobs' images, so prod never runs two versions at once | Demo data and sign-ins |
| `prod.json`, committed by the deploy | QA and dev |
| GitHub's deployment history for `prod` | The landing page's code: its status strip reads `prod.json` |

The same deploy steps run for a rollback as for a promotion ([DEP-04](../specification.md)): migrations, image update, `/version` and `/health/ready` checks, scheduled jobs, record, then smoke tests. A rollback isn't a special path that has to be tested separately; only the way the digest is chosen differs.

## What this demonstrates

- **Recovery is tested, not assumed.** A rollback that has never run is a hope. This one has a timed record.
- **Safety rules apply to the escape hatch too.** Rollback can't be used to deploy an untested build, and it still needs the reviewer's approval.
- **One deploy path.** Rollback reuses the promotion's deploy and checks, so it gets the same verification for free.
- **Data stays put.** Rolling back swaps the image only. The rule that makes that safe (backward-compatible migrations) is written down, even though this drill didn't need it.
- **Drills find paperwork gaps, not just bugs.** Nothing broke, but the records turned out to be less clear than they should be.

## Gaps and follow-ups

- **The record commit doesn't say "rollback".** The bot's commit message is `Record prod deployment: 0.2.18 (34670c4)`, the same as a promotion. The run summary says it was a rollback, and `release-history.sh` shows an older version reappearing, but someone reading git history alone can't tell. Worth adding the deployment's kind (promotion, override or rollback) to the record and its commit message. *Since done (2026-12-22, spec DEP-08): the record has a kind, the gate's reason and any override, the commit message names the kind (`Record prod rollback: …`), and `release-history.sh` shows it.*
- **GitHub's deployment entry names the workflow's commit.** The `prod` environment page lists the rollback against `a67b929`, the commit the workflow ran from, not 0.2.18's `34670c4`. That's how GitHub records deployments from workflow runs. The deployment record (`prod.json`) is the source of truth for what ran ([DEP-08](../specification.md)).
- **The approver is the bottleneck.** With one reviewer, recovery time is however long it takes that person to notice and click. On a team, more than one reviewer would be the first change.
- **Not tested: a rollback across a migration.** The two builds share a schema. A drill across a migration would need a release that adds one, and should follow the expand/contract rule in DB-03.
- **Not built: blue/green.** Prod runs one revision at a time, so a rollback replaces the running revision rather than shifting traffic back to one that's still running. *Since built (2026-12-21): switch back now moves visitors to the previous version in about 2½ minutes, with no migrations or new copy; see [case study 0013](0013-blue-green-deploys-on-prod.md).*
