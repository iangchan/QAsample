# 0004. Build once and promote one image digest through dev, QA and prod

- **Status:** Accepted. The deployment mechanism below (one run per commit, with approval gates) is replaced by [0016](0016-separate-promotion-workflows.md); building once and promoting the same digest still stands.
- **Date:** 2026-11-24
- **Related:** §10.1, OPS-03, ARCH-05, [0006](0006-use-ghcr.md), [0010](0010-configuration-from-environment.md)

## Context

A build has to move from dev to QA to prod, and what reaches prod must be exactly what QA tested.

## Options considered

1. **Branch per environment** (`dev`, `qa`, `main`). Each merge triggers a new build, so prod never runs the exact artifact QA tested, and the branches drift apart over time.
2. **Rebuild from a tag for each environment.** Better, but a rebuild can still pick up different base images or dependencies.
3. **Build once, promote the digest.** One image per commit on `main`, deployed to each environment by its immutable `sha256` digest.

## Decision

Build the container image once per commit on `main` and deploy the **same digest** to every environment:

- **dev:** deploys automatically on merge to `main`
- **QA:** deploys after manual approval
- **prod:** deploys after manual approval, once the QA test suites pass

The manual gates are GitHub Environments with a required reviewer.

## Consequences

- "What we tested is what we shipped" can be proven: `GET /version` reports the commit and the serving revision (OPS-03), and Azure reports the digest that revision runs, so the pipeline can compare them across environments. (Amended 2026-12-12: `/version` originally listed the image digest too, but an image can't contain its own digest, so it's read from Azure instead; see DEP-04.)
- Environment differences have to live outside the image ([0010](0010-configuration-from-environment.md)).
- Images are never deployed by `latest` or by another mutable tag.
