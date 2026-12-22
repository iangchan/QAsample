# 0019. Record each deployment in a committed environment file that the E2E tests read

- **Status:** Accepted
- **Date:** 2026-12-12
- **Related:** DEP-04, DEP-05, DEP-08, UI-04, OPS-03, [0010](0010-configuration-from-environment.md), [0016](0016-separate-promotion-workflows.md), [0018](0018-playwright-typescript.md)

## Context

The UI tests check that each environment is running the build the pipeline deployed (UI-04: the footer shows environment, version and commit). That check needs an **expected** build from a source other than the app. Comparing the footer with the app's own `/version` would only prove the app agrees with itself, not that the deploy took effect.

The expected build changes on every deploy, so it has to be updated by the pipeline, not by hand. The tests also need other per-environment settings, such as the base URL, that aren't secret. Until now everything lived in a gitignored `.env` file, which mixed secrets with plain settings and meant copying the deployed version in by hand.

## Options considered

1. **`.env` for everything.** Familiar, but manual: someone has to copy the version and commit after every deploy, and a stale value fails the test for the wrong reason. It also mixes secrets with plain settings.
2. **Variables passed by the pipeline only.** Automatic in CI, but local runs have no expected build without a manual step.
3. **Query GitHub's deployment records at test time** (`gh api .../deployments`). Automatic, but indirect: the expected value isn't visible anywhere in the repo, and every run needs the GitHub CLI signed in.
4. **A committed file per environment, rewritten by the deploy workflow.** Non-secret settings and the deployed build sit in `environments/<env>.json`. After each successful deploy, the workflow updates the file and commits it to `main`, so git becomes the record of what each environment runs.

## Decision

Use **option 4**. The deploy workflow's `record` job writes the base URL and the deployment (version, commit, digest, time, run link; since 2026-12-22 also its kind, the gate's reason and any test-gate override, spec DEP-08) to `tests/ContractDemo.E2E/environments/<env>.json` and commits it as `github-actions[bot]` with `[skip ci]`. The tests choose the file with `TEST_ENV` (default `local`) and compare the app with it. Secrets (the test-hooks key, the seed password) stay out of the file: `.env` locally, GitHub secrets in CI.

## Consequences

- No manual step: after a `git pull`, local runs expect exactly what the pipeline last deployed, and CI runs read the same file.
- A deploy that didn't take effect (old revision still serving, wrong image) fails the footer test with the expected and actual builds side by side.
- The repo shows when each environment changed and to what (`git log -- tests/ContractDemo.E2E/environments/dev.json`).
- One bot commit per deploy on `main`. Pushes made with `GITHUB_TOKEN` don't start workflows, so the commit can't trigger CI or another deploy, and `[skip ci]` makes that explicit. The bot commit gets no CI image of its own; the next real commit does.
- The `record` job is the only job with `contents: write`, and the callers (`deploy-dev.yml`, later the promotion workflows) must allow it. If `main` is later protected so that changes need pull requests, the bot needs an exemption, or this decision needs revisiting (for example, writing to a separate branch).
- A new environment needs its file added before its first deploy; the `record` job fails with a clear message otherwise.
- The file records a deploy only after it passed DEP-04's verification. A deploy that fails verification leaves the previous record in place.
