# 0021. Run prod's scheduled jobs from the app's own image, in job mode

- **Status:** Accepted
- **Date:** 2026-12-17
- **Related:** JOB-01, JOB-03, DM-01, DM-03, DEP-04, TH-01, [0001](0001-host-on-azure-container-apps.md), [0004](0004-promote-one-image-digest.md), [0009](0009-injectable-clock-and-test-hooks.md)

## Context

Prod is the public demo site. Visitors sign in with the demo accounts and change the data, so prod needs a scheduled reset back to the baseline (DM-03), and the daily contract job (JOB-01) has to run there on a schedule too. Dev and QA already run both through the test hooks (TH-01), when their tests need them; prod has no test hooks, by design.

The web app scales to zero, so an in-process timer can't be trusted to fire (JOB-03). Azure Container Apps Jobs can run a container on a cron schedule, but something has to decide **which code** the job container runs, and keep it in step with the app: a job running older code than the schema the app's migrations created could corrupt data.

## Options considered

1. **A separate job image** (a small console project). Clean separation, but a second image to build, scan, tag, promote and roll back, with its own version that can drift from the app's.
2. **A scheduled HTTP call to a protected endpoint** on the app (a job calling `POST /internal/reset` with a key). No second image, but it adds a reset route to prod, the one environment that must have none (TH-01), and a key to keep secret.
3. **The app's own image in job mode.** The same `ContractDemo.Web` entry point takes `--job <name>`, runs that job once against the same configuration and services, and exits with a code the job runner can read. The scheduled Job runs the app's digest with different arguments.

## Decision

Use **option 3**.

- `ContractDemo.Web --job daily` runs the daily job; `--job demo-reset` restores the demo baseline. The process exits 0 on success, 1 if the job failed, and 2 if it can't run: an unknown name, or `demo-reset` without demo mode (`Demo:Enabled`). The reset checks demo mode itself, so a misconfigured job can't wipe an environment that isn't the demo site.
- Terraform creates the Jobs in prod only (`demo_enabled`, `daily_job_enabled`): the daily job at 06:00 UTC, the reset on Mondays at 05:00 UTC. They use the app's Key Vault secrets and registry credentials. The daily job signs in as the app's identity. The reset signs in as a separate **maintenance identity**: it clears all data, audit history included, and in prod the app's identity may not delete audit entries (AU-03). Giving that right to a different identity, used only by the reset, keeps the web app (which visitors reach) unable to erase audit history. The identity needs a one-time SQL grant (`infra/sql/grant-maintenance-identity.sql`).
- The Jobs start on the same placeholder image as the app, and Terraform ignores their image afterwards. The deploy owns it: once the app is verified on a new digest, the deploy moves every Job in the environment's resource group to that digest and checks Azure reports it (DEP-04). Its identity gets "Container Apps Jobs Contributor" on each Job alone. ("Container Apps Contributor", which it holds on the app, doesn't cover Jobs, despite the docs' description of it.)
- After a prod promotion, the Bruno smoke tests check the sign-in page lists the demo accounts (DM-01), and that the test hooks are absent (TH-02).

## Consequences

- One image, one version, one rollback. Rolling prod back moves the Jobs back with the app, since a rollback is a deploy.
- A Job can never run a build that hasn't passed QA's gate: it only ever runs a digest the app was deployed with.
- The web app's startup path now has a second mode. It's small (a branch on one configuration value) and covered by unit tests of the exit codes.
- A deploy that can't move a Job fails, even though the app itself is fine. That's deliberate: the alternative is a Job silently running the old code against the new schema.
- Until the first deploy after `terraform apply`, the Jobs run the placeholder image, which serves web pages and never exits: a scheduled run in that window times out after 30 minutes and changes nothing.
- Dev and QA have no Jobs, so nothing changes their data except their tests.
- The first reset in prod ran as the app's identity and failed on the audit table's DENY DELETE, which is what AU-03 asks for. Rather than weaken that DENY (or keep visitors' audit history across resets, which nobody needs), the reset got its own identity.
