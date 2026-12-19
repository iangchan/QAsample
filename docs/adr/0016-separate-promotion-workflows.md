# 0016. Deploy with three separate workflows: dev on merge, QA and prod by manual promotion

- **Status:** Accepted
- **Date:** 2026-12-11 (updated 2026-12-19: a required reviewer on prod)
- **Related:** §10.1, §10.6 (DEP-01 to DEP-07), DB-02, DB-03, OPS-03. Replaces the deployment mechanism in [0004](0004-promote-one-image-digest.md); 0004's build-once, promote-the-digest decision still stands.

## Context

[ADR 0004](0004-promote-one-image-digest.md) decided to build one image per commit on `main` and deploy the same digest to dev, QA and prod. It implied one pipeline run per commit, with QA and prod as later jobs behind approval gates.

In practice, dev, QA and prod move at different speeds. Dev should follow every merge. QA is promoted when a set of changes is ready to test, and prod when QA has passed, often days apart. With one run per commit, every merge would leave a run waiting at the QA gate, and promoting a build would mean finding and approving the right old run.

Prod also needs a dependable rollback for a serious bug found after release.

## Options considered

1. **One workflow, gated jobs** (0004 as written). Every run carries its digest through dev → QA → prod, pausing at approval gates. Simple to describe, but runs pile up waiting, and promotion is tied to a specific commit's run rather than to what's actually running.
2. **Branch per environment** (`develop`, `qa`, `main`). Rejected in 0004: each merge rebuilds the image, so prod never runs the exact artifact QA tested.
3. **Separate workflows, promotion by what's running.** Dev deploys on every merge. QA and prod are each promoted by a manually started workflow that deploys whatever digest the previous environment is running.

## Decision

Option 3, with three workflows sharing one reusable deploy workflow:

| Workflow | Trigger | Deploys |
|---|---|---|
| `deploy-dev.yml` | CI succeeds on `main` | The digest CI just published |
| `promote-qa.yml` | Manual (**Run workflow**) | The digest dev is running, then starts QA's tests (`test-environment.yml`) |
| `promote-prod.yml` | Manual (**Run workflow**) | The digest QA is running, only if QA's test suites passed for it (unless overridden, below); or, for rollback, a digest prod has run before |

The source environment's Container App is the source of truth for "what to promote". Images are still only ever deployed by digest.

QA's tests start automatically after every QA promotion rather than by hand. Promotions are decisions (is this build ready for QA, for prod?), so a person makes them. Whether QA's build should be tested has only one answer, so a manual step would add a chance to forget without adding judgment. The test workflow can still be started by hand to rerun the suite. Its runs are separate workflow runs named `Tests on <env>: <digest>`, not jobs inside the promotion, so the prod gate can find them by digest (spec DEP-03, DEP-10).

The QA test gate is a strong default, not an absolute block. Test results inform the release decision; a person makes it. `promote-prod.yml` can override the gate with an explicit input and a required written reason, for cases like an urgent security or database fix shipping alongside a known minor bug. The override, its reason, who made it and the test results it overrode are recorded with the deployment.

## Consequences

- Each environment moves when it should: dev on every merge, QA and prod when a person decides.
- QA tests exactly what prod receives: the prod promotion deploys QA's running digest and checks that QA's tests passed for it.
- Urgent fixes aren't held hostage by unrelated failing tests, but every bypass is deliberate and auditable. Prod's history shows how often the gate is overridden; frequent overrides would mean the suites are flaky or too strict, and need fixing rather than bypassing.
- No environment has a branch, so "the code QA is running" is found through the build's commit: every image reports it at `/version`, each environment's deployment record holds it, and that record's git history is the environment's release history (spec DEP-09). (Builds that reached QA or prod were tagged `qa-<version>` and `prod-<version>` until spec 0.37; each image now gets one `v<version>` tag instead.)
- Rollback is not a special procedure: it's the normal prod promotion with an older digest, through the same checks and steps.
- Every deployment is recorded in GitHub's deployment history per environment, with its digest, so prod's previous digests are always available for rollback.
- Rollback replaces the image, not the database. It's only safe because migrations are backward compatible (DB-03). A release whose migration can't support the previous version must not be rolled back by image alone.
- Images that have run in prod must never be deleted from GHCR, or rollback to them becomes impossible (DEP-07).
- Promotion depends on the source environment being healthy and reachable. If dev is broken, QA can still be deployed from a known digest by passing it explicitly.
- Approval gates (GitHub Environment required reviewers) become optional: starting a promotion is already a deliberate act. They can be added to `prod` later if more people deploy.

## Update (2026-12-19): a required reviewer on prod

`prod` now has a required reviewer. GitHub can't limit who may start a particular workflow (anyone with write access can run any manual workflow), so the reviewer list is what decides who can release: anyone can start `promote-prod.yml`, but its deploy job waits until a reviewer approves, and GitHub records who approved and when. The gate job runs before the environment is entered, so the approver sees QA's test result first, and a build that fails the gate never asks for approval. Admin bypass is off, so the rule applies to repository admins too. Self-review is allowed: on a one-person project the person who starts a promotion is also its only possible approver.

`qa` has no reviewer. Its test job (`test-environment.yml`) also runs in the `qa` environment for its secrets, so a reviewer there would hold every QA test run, including the automatic one after each promotion, and add a second approval to every QA release without adding judgment.

The reviewer is set on the GitHub Environment by hand, like the environments' branch rules; GitHub configuration isn't in Terraform.
