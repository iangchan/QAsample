# 0005. Use GitHub-hosted runners only

- **Status:** Accepted
- **Date:** 2026-11-24
- **Related:** [0003](0003-use-terraform.md), [0004](0004-promote-one-image-digest.md)

## Context

The original plan was a self-hosted runner on my home machine. The repo will be public, though. On a public repo, anyone can open a pull request from a fork that edits a workflow to `runs-on: self-hosted`. Once approved (or if approval is misconfigured), that code runs on the home machine, where it could read local files, persist a backdoor or scan the home network. GitHub warns against self-hosted runners on public repos for this reason.

The pipeline's workload is light: builds, tests and deploys, nothing that needs special hardware.

## Options considered

1. **Self-hosted runner for everything.** Most control, but the highest risk, and jobs stall whenever the machine is off.
2. **Hybrid.** GitHub-hosted runners for pull requests, self-hosted for deploys from `main`. Safer, but it still means hardening and maintaining a home runner.
3. **GitHub-hosted runners only.** No home machine involved.

## Decision

Use GitHub-hosted runners (`ubuntu-latest`) for every workflow.

## Consequences

- No attack surface at home, and nothing to patch or keep switched on.
- Free and unlimited for public repos. While the repo is private, runs use the free plan's monthly minutes. (The repo has been public since 2026-12-20.)
- Deploys reach Azure with OIDC, so no Azure credentials are stored in GitHub.
- Revisit only if a job needs hardware or network access that hosted runners can't provide.
