# 0006. Use GitHub Container Registry for images

- **Status:** Accepted
- **Date:** 2026-11-24
- **Related:** [0004](0004-promote-one-image-digest.md)

## Context

Container images need a registry that GitHub Actions can push to and Azure Container Apps can pull from.

## Options considered

1. **Azure Container Registry.** Integrates natively with Azure, but even the Basic tier costs about $5/month.
2. **GitHub Container Registry (GHCR).** Built into GitHub. Pushes authenticate with the workflow's own `GITHUB_TOKEN`, and public images are free.

## Decision

Push images to GHCR, tagged with the git SHA, and deploy them by digest.

## Consequences

- No registry cost, and no registry credentials stored in GitHub.
- Images sit next to the code, so anyone reading the repo can see what each build produced.
- While the repo is private, the images are private too, so Container Apps needs a read-only pull credential. That credential lives in Key Vault. Once the repo and images are public, it's no longer needed.
- **Update, 2026-12-20:** the image is public, and the pull credential is gone: every environment pulls anonymously. Leaving it in place wasn't harmless. A rebuilt QA had only the placeholder value, and GHCR refuses a pull with bad credentials even for a public image ([case study 0011](../case-studies/0011-qa-teardown-and-rebuild-drill.md)).
