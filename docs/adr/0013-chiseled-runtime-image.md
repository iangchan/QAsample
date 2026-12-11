# 0013. Use a chiseled, non-root runtime image pinned by digest

- **Status:** Accepted. The choice of distribution (Ubuntu chiseled) is replaced by [0017](0017-azure-linux-distroless-runtime.md), Azure Linux 3.0 distroless; the minimal, non-root, digest-pinned approach below still stands.
- **Date:** 2026-11-27
- **Related:** NFR-03, [0004](0004-promote-one-image-digest.md)

## Context

The image is scanned with Trivy, and the build fails on high or critical vulnerabilities (NFR-03). Every package in the image is something that can be vulnerable. The app also needs ICU (international components for Unicode): the SQL Server client and US-format number and date formatting depend on it.

## Options considered

1. **The standard Debian-based `aspnet` image.** Easy, but it includes a shell, a package manager and many packages the app never uses.
2. **Alpine.** Small, but it uses a different C library, which can change behaviour, and ICU has to be added by hand.
3. **Ubuntu chiseled (`aspnet:10.0-noble-chiseled-extra`).** Contains only what .NET needs, plus ICU and time zone data. It has no shell and no package manager, and it runs as a non-root user by default.

## Decision

Use a multi-stage Dockerfile:

- **Build stage:** the .NET SDK image.
- **Runtime stage:** `aspnet:10.0-noble-chiseled-extra`, running as the non-root app user.

Both base images are pinned by `sha256` digest.

## Consequences

- A small image (about 160 MB for the base) with far fewer packages to scan or patch.
- **No shell, so no `docker exec` debugging.** Diagnose problems through logs, health endpoints and metrics instead.
- **No Docker `HEALTHCHECK`:** the image has no `curl` or shell to run one. Container Apps probes `/health/live` and `/health/ready` over HTTP instead.
- Pinned digests mean base images never change silently. Updating them is a deliberate change, which Dependabot or a scheduled rebuild can automate.
