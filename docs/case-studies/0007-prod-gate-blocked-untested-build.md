# Case study 0007: the prod gate refused a build QA hadn't tested

> **Date:** 2026-12-15 · **Status:** passed. The gate blocked the promotion exactly as specified
> **Evidence:** [prod promotion run 49467192323](https://github.com/iangchan/QAsample/actions/runs/49467192323) (blocked) · [log excerpt](evidence/0007/promote-prod-49467192323-blocked.log) · [job summary screenshot](evidence/0007/promote-prod-blocked-summary.png) · [QA promotion run 49466310047](https://github.com/iangchan/QAsample/actions/runs/49466310047) (passed)

## Summary

The pipeline is built so that a person can't put an untested build into prod by accident. Promoting to prod is a manual step, and manual steps are where mistakes happen: promoting the wrong build, promoting before the tests ran, or promoting because "it deployed fine to QA". So the prod promotion doesn't trust the person starting it. It checks for evidence that QA's test suites passed against the **exact image digest** being promoted, and refuses without it ([DEP-03](../specification.md), [ADR 0016](../adr/0016-separate-promotion-workflows.md)).

The first promotion to prod tested that constraint. Build 0.2.16 had just been promoted to QA and deployed cleanly there, but no QA test run existed for it yet. The design says that promotion must be refused. It was: the gate found no passing test run for the digest, stopped the workflow in 10 seconds, and never signed in to Azure. Prod was untouched.

## What happened

| When (UTC) | Event |
|---|---|
| 2026-12-15 04:51 | [Promote to QA](https://github.com/iangchan/QAsample/actions/runs/49466310047) deploys build 0.2.16 (commit `cde5c78`, digest `sha256:0b5f8d01…`), the build dev was running. Migrations, verification and the deployment record all pass |
| 04:58:06 | **Promote to prod** started with the defaults: no digest (promote what QA runs) and no override. No QA test run exists for this build, so the expected result is a block |
| 04:58:12 | The resolve step reads QA's deployment record, confirms QA's `/version` reports commit `cde5c78`, and picks digest `sha256:0b5f8d01…` |
| 04:58:13 | The gate looks for a completed run of `test-environment.yml` named `Tests on qa: sha256:0b5f8d01…`. There is none |
| 04:58:13 | `##[error]QA's tests: never run against this digest. Prod only receives builds that passed QA's tests (DEP-03).` The job summary reads **Prod promotion: blocked**. The deploy job is skipped |

## The constraints, and the mistakes they prevent

`promote-prod.yml` decides what to deploy and whether it may, without relying on the person who started it to have checked:

| Constraint | Human error it prevents |
|---|---|
| The digest comes from QA's committed deployment record, not from a person typing it | Promoting the wrong build, or a build QA never ran |
| QA's live `/version` must report the record's commit | Promoting from a stale record after QA changed |
| A passing QA test run must exist **for that digest**, matched by name (`Tests on qa: <digest>`) | Promoting a build that deployed but was never tested, or one whose tests passed for an older build |
| Only pipeline test runs count | "I ran the tests locally": a claim, not a record of which build was tested |
| Only `main` can deploy to prod (the GitHub Environment's branch rule) | A modified workflow on another branch skipping the gate |
| An override needs an explicit flag **and** a written reason; a blank reason is refused | Bypassing the gate casually or without a trace |
| Every override records who, why, and the test results it overrode | Overrides becoming invisible habits |
| A rollback target must appear in prod's own deployment history | "Rolling back" to a build prod has never run |

### Why "deployed to QA" isn't enough

QA's deploy proves the image starts, its migrations apply and it answers on the right commit. It says nothing about whether contracts can still be approved, whether the audit log records the right actor, or whether a form rejects a bad date. The test suites check that. The pipeline records "deployed" and "tested" as separate facts, and prod requires both.

## What the refusal looked like

A block is only useful if the person blocked knows what to do next. The run ended with:

- a job summary stating **Prod promotion: blocked**, with the digest, where it came from, QA's test result (`never run against this digest`) and the gate's state (`failed`)
- an error annotation naming the rule (DEP-03) and the way forward: run the tests, or rerun with `override_test_gate` and a reason

## What this demonstrates

- **Guardrails over good intentions.** The safe path is enforced by the pipeline, not left to a checklist someone has to remember.
- **Evidence, not assertion.** Prod accepts a build because GitHub recorded a passing test run against that digest, not because someone says it was tested.
- **Overrides exist, and they're accountable.** Urgent fixes aren't held hostage by an unrelated failing test (ADR 0016), but every bypass leaves a named, written record.
- **Fail early and harmlessly.** The gate runs before any Azure sign-in, so a refused promotion changes nothing.
- **Testing the pipeline's own rules.** A gate that has never been seen to block is an assumption. This run shows it blocking for the reason the spec gives.

## Gaps and follow-ups

- **The QA test workflow comes next.** `test-environment.yml` will run the Playwright (and later Bruno) suites against QA after each promotion, under the run name the gate looks for. Once it exists, a build that passes on QA goes to prod without an override.
- **Until then, prod promotions use the override**, with a written reason. The first overridden promotion will be linked here to show the audit trail.
- **QA and prod start with empty databases.** QA can be seeded through its test hooks. Prod has none, so its demo data (DM-01) is still to come.

*Since done: QA's test workflow has run after every promotion since 2026-12-15, and the Bruno suite joined it; prod has had its demo data and a weekly reset since 2026-12-17 (DM-01, DM-03).*
