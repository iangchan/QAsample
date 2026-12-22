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
3. **Blue/green, switch by hand later**: deploy and check the new revision, then stop; a person tries it by hand and switches with a second approval. Either a waiting job at the end of the same run, or a separate workflow (like App Service's deployment slots and "swap").
4. **Gradual (canary)**: move 10%, then 50%, then 100% of traffic, watching the metrics. Needs enough traffic for the metrics to mean something, which a demo site doesn't have.

## Decision

**Options 2 and 3, as separate prod workflows.** Every environment deploys blue/green; dev and QA always switch automatically. Prod has two release paths:

- **Promote to prod** switches automatically, after the smoke tests, for small changes.
- **Stage prod** deploys the same way through the same gate and approval but stops before the switch, for a change to try by hand first. **Finish prod staging**, approved again, then switches visitors to the staged version, or discards it. It also does **switch back**.

The first version (2026-12-21, spec 0.56) put both paths in Promote to prod, as a choice, with the switch as a job left waiting for approval at the end of the run. Separate workflows say what they do in their names, don't leave a run waiting for hours, and put every move of visitors between existing versions (switch to staged, switch back, discard) in one place. The steps they share (verify a revision, smoke-test it, switch traffic, record) are composite actions in `.github/actions/`, and the gate is one reusable workflow (`prod-gate.yml`), so nothing is written twice.

- Traffic is set by **revision name**, always 100% to one revision. "Latest revision" isn't used: in multiple mode it would send visitors to a new revision as soon as it exists. The deploy replaces the whole traffic list (a PATCH, `set-traffic.sh`), since the Azure CLI's own command merges into it and leaves stale entries.
- Terraform creates the app and then **ignores its traffic**, as it ignores the image: the deploy owns both. It sets `max_inactive_revisions = 10`: left unset, Azure reported 0 and deleted turned-off revisions by itself, including ones switch back needs ([case study 0013](../case-studies/0013-blue-green-deploys-on-prod.md)).
- After the switch, the previous revision is **turned off** (deactivated, not deleted). Keeping it on would double prod's container cost (it keeps one replica always on) for an instant switch back that takes about a minute anyway: **switch back** turns it on and moves visitors to it, with no new revision and no migrations.
- When automatic switching runs the smoke tests inside the job that holds the Azure sign-in, their npm packages are installed from the lock file with install scripts off.
- The scheduled Jobs (ADR 0021) move to the new image at the switch, not before, so they never run a build visitors don't.
- Finish prod staging finds the staged revision in Azure, never from typed input. Its name records the run that deployed it, which must be a successful Stage prod run from `main`; its image must be one of ours by digest. It's checked and smoke-tested again before the switch, since it may have waited hours.
- One prod workflow at a time, shared by all three.

## Consequences

- A build that fails its checks never reaches visitors: the new revision is turned off and the old one kept serving throughout.
- Both revisions share one database, and the migrations run before the new revision starts, while the old one serves visitors. DB-03's expand/contract rule was already required for rollback; it now matters on every deploy, and extends to new values in existing data (two releases: read it, then write it).
- Anything done on the new revision before the switch (tests, or a person trying it) changes the real database. The smoke tests are read-only; manual checks should change as little as possible.
- A staged version costs a second running copy until it's switched to or discarded. Any later deploy turns it off. A Finish prod staging run waiting for approval holds the prod lock, so other prod workflows queue behind it.
- Switch back only reaches releases recorded with a revision (deployed blue/green); older ones need a rollback by digest.
- In-place Terraform change (revision mode), with no downtime: the running revision keeps its traffic.
