# 0025. Blue/green deploys with Container Apps revisions

- **Status:** Accepted
- **Date:** 2026-12-21
- **Related:** DEP-04, DEP-06, DEP-11, DEP-12, DB-03, JOB-03, [0001](0001-host-on-azure-container-apps.md), [0016](0016-separate-promotion-workflows.md), [0021](0021-scheduled-jobs-run-the-app-image.md)

## Context

Until 2026-12-21 each Container App ran in single-revision mode: a deploy replaced the running revision, and Azure moved visitors to the new one as soon as it started. The deploy then checked `/version` and `/health/ready`, and prod's Bruno smoke tests ran after that. So every check ran with visitors already on the new build: a build that failed them was live until someone rolled back, and a rollback was a full redeploy, migrations included.

Container Apps can instead keep several revisions running side by side ("multiple" revision mode), each with its own address, and send traffic to whichever revisions the app says.

## Options considered

1. **Keep single-revision mode**, and rely on QA's tests and fast rollback. Simplest; checks still run against live traffic.
2. **Blue/green, always automatic**: start the new revision with no traffic, check it at its own address, switch. Running the smoke tests before the switch puts them in the deploy job, which holds prod's Azure sign-in (GitHub ties the sign-in to the job's environment, so a later job in that environment needs approval again).
3. **Blue/green, switch after a second approval**: the switch is its own job in the `prod` environment, so it waits for a reviewer. The smoke tests run in between in a job with no Azure access, and a person can try the new revision by hand.
4. **Gradual (canary)**: move 10%, then 50%, then 100% of traffic, watching the metrics. Needs enough traffic for the metrics to mean something, which a demo site doesn't have.

## Decision

**Options 2 and 3, chosen per prod promotion.** Every environment deploys blue/green; dev and QA always switch automatically, and a prod promotion has a `switch` choice: *automatically* (after the smoke tests, for small changes) or *after a second approval* (to try a riskier change by hand first).

- Traffic is set by **revision name**, always 100% to one revision. "Latest revision" isn't used: in multiple mode it would send visitors to a new revision as soon as it exists. The deploy replaces the whole traffic list (a PATCH, `set-traffic.sh`), since the Azure CLI's own command merges into it and leaves stale entries.
- Terraform creates the app and then **ignores its traffic**, as it ignores the image: the deploy owns both.
- After the switch, the previous revision is **turned off** (deactivated, not deleted). Keeping it on would double prod's container cost (it keeps one replica always on) for an instant switch back that takes about a minute anyway: **switch back** turns it on and moves visitors to it, with no new revision and no migrations.
- When automatic switching runs the smoke tests inside the job that holds the Azure sign-in, their npm packages are installed from the lock file with install scripts off.
- The scheduled Jobs (ADR 0021) move to the new image at the switch, not before, so they never run a build visitors don't.
- One prod promotion at a time, from the gate to the switch. A switch approved late first checks the revisions are as the deploy left them.

## Consequences

- A build that fails its checks never reaches visitors: the new revision is turned off and the old one kept serving throughout.
- Both revisions share one database, and the migrations run before the new revision starts, while the old one serves visitors. DB-03's expand/contract rule was already required for rollback; it now matters on every deploy, and extends to new values in existing data (two releases: read it, then write it).
- Anything done on the new revision before the switch (tests, or a person trying it) changes the real database. The smoke tests are read-only; manual checks should change as little as possible.
- A promotion that waits for its switch approval holds the prod promotion lock: a second one queues behind it.
- Switch back only reaches releases recorded with a revision (deployed blue/green); older ones need a rollback by digest.
- In-place Terraform change (revision mode), with no downtime: the running revision keeps its traffic.
