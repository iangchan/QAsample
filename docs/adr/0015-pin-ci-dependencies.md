# 0015. Pin CI actions to commit SHAs and run Trivy from its pinned image

- **Status:** Proposed
- **Date:** 2026-11-27
- **Related:** NFR-03, NFR-06, [0005](0005-use-github-hosted-runners.md), [0011](0011-test-tooling.md), [0013](0013-chiseled-runtime-image.md)

## Context

The CI pipeline runs third-party code (GitHub Actions and the Trivy scanner) with access to the workflow's token, which can push images to GHCR. A Git tag such as `v4` can be moved to point at different code at any time. Compromised tags have caused real supply-chain attacks on popular actions, including actions in the security-scanning space.

## Options considered

1. **Reference actions by tag** (`actions/checkout@v7`). The most common and easiest to read, but the code that runs can change without any change to this repo.
2. **Pin actions to full commit SHAs**, with the tag in a comment, and let Dependabot propose updates. The code that runs is fixed until a reviewed PR changes it.
3. **For Trivy specifically:** use a wrapper action, or run the official Trivy container image pinned by digest. The image needs no extra action and gives the same results.

## Decision

- Pin every action to a full commit SHA, with the release tag as a trailing comment. Dependabot (`.github/dependabot.yml`) proposes weekly updates for actions, NuGet packages and Dockerfile base images.
- Run Trivy from `ghcr.io/aquasecurity/trivy`, pinned by version and digest, instead of through a wrapper action.
- Give each job the least `permissions` it needs: `contents: read` by default, `packages: write` only for the image job.

## Consequences

- An upstream tag being moved or hijacked can't change what runs here.
- Updates arrive as Dependabot PRs that CI checks before merge, instead of silently.
- SHAs are less readable than tags, so the tag comment must stay accurate. Dependabot updates both.
- Revisit if GitHub's immutable actions or releases make tag references safe.
