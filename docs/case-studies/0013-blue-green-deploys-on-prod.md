# Case study 0013: building blue/green deploys, and testing every path on prod

> **Date:** 2026-12-21/22 (runs are in UTC, on the 22nd) · **Status:** passed. Every prod release path worked on prod with no visitor interruption. The tests found three problems, all fixed: a race with Azure, a design that mixed two release styles, and Azure deleting the versions that switch back needs
> **Evidence:** [run timings](evidence/0013/run-timings.txt) · [first dev try's errors](evidence/0013/dev-first-try-failure.log) · [prod's revisions during the test](evidence/0013/prod-revisions.txt) · prod runs: [Stage prod 50939481368](https://github.com/iangchan/QAsample/actions/runs/50939481368), [switch to staged 50941652436](https://github.com/iangchan/QAsample/actions/runs/50941652436), [Promote to prod 50944092116](https://github.com/iangchan/QAsample/actions/runs/50944092116), [switch back 50950294843](https://github.com/iangchan/QAsample/actions/runs/50950294843), [Stage prod 50951303954](https://github.com/iangchan/QAsample/actions/runs/50951303954), [discard 50952228481](https://github.com/iangchan/QAsample/actions/runs/50952228481)

## Summary

Until this change, a deploy replaced the running version, and Azure moved visitors to the new one as soon as it started. Every check ran with visitors already on the new build, and prod's smoke tests ran last of all. If a build failed them, it stayed live until someone rolled it back ([case study 0010](0010-prod-rollback-drill.md)).

Blue/green ([ADR 0025](../adr/0025-blue-green-deploys.md), [DEP-12](../specification.md)) starts the new version beside the live one, with no visitors. It checks the new version at its own private address and runs prod's smoke tests there. Only then does it move visitors and turn the old version off. The old version is kept, so it can be switched back to without a redeploy.

It was built on dev, then QA, then prod, and every prod path was then run on prod itself:

| Path | What it does |
|---|---|
| **Promote to prod** | Stages and finishes in one run, with one approval, for small changes |
| **Stage prod**, then **Finish prod staging** | Stages the new version for a person to try by hand, then a second approval switches visitors to it, or discards it |
| **Finish prod staging: switch back** | Turns the previous version on again and moves visitors back: no new copy, no migrations |

All the prod runs deployed the same build prod was already running (0.2.26), so any problem would come from the pipeline, not the code. Visitors were never interrupted. All five Grafana alert rules stayed quiet, including "Prod is down", which checks from Montreal and Ohio every 2 minutes.

## What happened

| When (UTC, 22nd) | Event |
|---|---|
| 00:08 | **First blue/green deploy, on dev, fails safely.** Traffic is pinned to the live version, then starting the new version is refused: *"Cannot modify a container app … because there is an active provisioning operation in progress"*. The cleanup step then fails too, looking for a version that was never created. Dev's visitors stayed on the live version throughout |
| 00:10 | Fixed (`a61914a`): wait for Azure to finish each change before the next. Rerun passes: new version checked at its own address, visitors switched, old version turned off, record committed |
| 00:14 | QA switched to blue/green and promoted the same way; QA's full test run (Bruno, Playwright, ZAP) passes against the new version at 00:31 |
| | **Design review.** The first design put both prod styles in Promote to prod as a choice, with the switch left waiting for approval at the end of the run. The project owner asked for separate workflows instead; rebuilt as Promote to prod, Stage prod and a switching workflow (`2e62876`), with the shared steps as composite actions so nothing is written twice. Dev deploy re-checked |
| 00:54 | **Stage prod.** Gate passes (QA's tests passed for this digest). Approved at 01:01:51; staged, checked and smoke-tested (14 of 14 requests) at its own address by 01:05:11. Visitors untouched |
| 01:07 | **Switch to the staged version.** Approved at 01:12:49. It confirms the staged version came from that Stage prod run and runs our image, checks and smoke-tests it again, switches visitors, turns the old version off, and records it at 01:14:28 |
| 01:23 | **Promote to prod.** Approved at 01:50:09. Deployed, checked, smoke-tested at its own address, switched automatically, both scheduled jobs moved, recorded at 01:54:11 |
| 02:03 | **Switch back.** Approved at 02:03:58. The previous version is found in prod's record and turned on at 02:04:13, checked and smoke-tested, and visitors are moved to it by 02:05:36. Recorded as "Record prod switch back" at 02:06:28 |
| 02:09 | **Stage prod**, approved at 02:13:05, staged by 02:15:10 |
| 02:15 | **Discard.** Approved at 02:35:10; the staged version is turned off at 02:35:26. Visitors never moved; nothing recorded |
| ~02:38 | **Found:** prod's oldest turned-off version is gone. Azure deleted it by itself |

The switching workflow was called "Switch prod" during the test (the run timings show that name). It was renamed **Finish prod staging** afterwards, since it also discards.

| Measure (from approval) | Time |
|---|---|
| Stage prod: staged, checked and smoke-tested | 3 min 20 s (2 min 5 s the second time) |
| Switch to the staged version, recorded | 1 min 39 s |
| Promote to prod: deployed, tested, switched, recorded | 4 min 2 s |
| Switch back: turned on, tested, switched, recorded | 2 min 30 s |
| Discard | 16 s |

For comparison, the rollback drill in case study 0010 took 3 min 28 s from approval to passing smoke tests, and its smoke tests ran with visitors already on the rolled-back build.

## Finding 1: Azure is still busy after it says the traffic changed

The deploy sets traffic by replacing the app's traffic list, then waits until the list reads back as expected. On dev, the next step (starting the new version) came 3 seconds later and was refused: Azure was still applying the traffic change. The new list was already visible, so waiting for the list wasn't enough.

The fix waits until the app's provisioning state is `Succeeded` before and after every traffic change, before starting the new version, and after every turn-off. The cleanup step also now checks that the new version exists before trying to turn it off. The failure was safe by design: visitors were pinned to the live version before anything else happened.

## Finding 2: one workflow with a choice mixed two release styles

The first design gave Promote to prod a choice, "automatically" or "after a second approval", with the second approval as a job left waiting at the end of the run. In review, the project owner pointed out that trying a release by hand and switching to it are separate decisions, and should be separate workflows. That's the same pattern as App Service's deployment slots and "swap".

The rebuild separated them without duplicating anything:

- the gate became one reusable workflow, shared by Promote to prod and Stage prod;
- checking a version, smoke-testing it, switching traffic and recording a deployment became composite actions, shared by the deploy and Finish prod staging.

Finish prod staging never takes a version name as input. It finds the staged version in Azure, and refuses it unless its name points to a successful Stage prod run from `main` and it runs one of the project's images by digest. Then it checks and smoke-tests it again, since a staged version may wait hours.

## Finding 3: Azure deleted the version switch back needs

After the last Stage prod run, the oldest turned-off version had disappeared. No workflow deletes versions. The app's `maxInactiveRevisions` setting read **0**: Terraform had never set it. Azure was free to delete turned-off versions, and did.

Switch back needs the previous version to still exist. If it's gone, switch back stops with an error before touching visitors, and the fallback is a rollback by digest, a full redeploy. Nothing was lost this time: the version that switch back needed next was still there. Terraform now sets `max_inactive_revisions = 10` in every environment, applied to dev, QA and prod as an in-place change with no downtime. Turned-off versions cost nothing.

## What this demonstrates

- **A broken build never reaches visitors.** Checks and smoke tests run before the switch, and a failed check turns the new version off.
- **The failure paths were exercised, not just the happy ones.** The first dev deploy failed for real, and visitors stayed on the live version, as designed.
- **Recovery got faster and lighter.** Switch back runs no migrations and starts no new copy.
- **Review changed the design.** The first version worked, but the owner's review produced a clearer one, and the rebuild reused shared steps instead of copying them.
- **Testing on the real environment finds real-environment problems.** Azure's own clean-up of turned-off versions would never show up in a design review. It showed up in a test run.

## Gaps and follow-ups

- **Not tested: two different builds.** Every run deployed 0.2.26, so the test proves the pipeline, not a real change of behaviour. The first real release through Stage prod will be the next test.
- **Not tested: a switch back across a migration.** Both versions shared a schema. DB-03's expand/contract rule (now also covering new values in existing data) is what makes that safe, and it's written down but not yet exercised.
- **The deployment's kind is only partly recorded.** Switch back says so in its commit message; promotion, staged switch and override all say "deployment". Recording the kind in `prod.json` is the next planned change. *Since done (2026-12-22, spec DEP-08), and first used on prod with a real build in [case study 0014](0014-tenant-filter-and-a-staged-release.md).*
- **Azure's clean-up rule isn't fully understood.** With the limit at 0, it deleted the oldest turned-off version but kept a newer one. The limit of 10 removes the risk either way; a later check should confirm turned-off versions now survive.
