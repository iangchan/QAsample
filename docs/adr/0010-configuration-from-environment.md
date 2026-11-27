# 0010. Configure the app from the environment and Key Vault only

- **Status:** Accepted
- **Date:** 2026-11-26
- **Related:** ARCH-05, NFR-06, [0004](0004-promote-one-image-digest.md)

## Context

Promoting one image digest ([0004](0004-promote-one-image-digest.md)) only works if the image contains nothing environment-specific. Secrets must never be committed (NFR-06).

## Decision

- The image contains only defaults that are safe everywhere (`appsettings.json`), with no per-environment config files.
- Each environment supplies its settings as environment variables, set by Terraform on the container app.
- Secrets (database connection, JWT signing key, test-hook key) come from Azure Key Vault. Each app reads its own vault through its managed identity, so it holds no credentials of its own.
- Locally, `compose.yaml` supplies placeholder values that are clearly marked as local only.

## Consequences

- The same image runs anywhere, so configuration bugs show up as environment differences rather than build differences.
- No real secret ever appears in the repo, in an image, or in GitHub Actions logs.
- Every setting must be documented, because nothing is visible in a per-environment file. `.env.example` and the README list them.
