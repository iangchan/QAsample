# 0017. Use the Azure Linux 3.0 distroless runtime image

- **Status:** Accepted
- **Date:** 2026-12-11
- **Related:** NFR-03, CI-03, [0013](0013-chiseled-runtime-image.md) (replaces its choice of distribution), [0007](0007-aspnet-core-mvc-layered.md), [case study 0001](../case-studies/0001-trivy-blocked-vulnerable-base-image.md)

## Context

[ADR 0013](0013-chiseled-runtime-image.md) chose Ubuntu chiseled (`aspnet:10.0-noble-chiseled-extra`) as a minimal, non-root runtime image pinned by digest.

On 2026-12-10 the Trivy gate (CI-03) blocked every image build: a HIGH vulnerability in glibc (CVE-2026-136270, `libc6` 2.39-0ubuntu8.12) was published, and Ubuntu shipped the fix (8.13). Microsoft's newest chiseled image, built 2026-12-08, still contained the vulnerable version on 2026-12-11, and chiseled images have no package manager, so we couldn't patch it ourselves ([case study 0001](../case-studies/0001-trivy-blocked-vulnerable-base-image.md)).

With Ubuntu chiseled, an OS fix has to pass through two vendors: Canonical publishes it, then Microsoft rebuilds the .NET image on it. Nothing could be released until both had.

## Options considered

Each candidate was scanned on 2026-12-11 with the pipeline's own pinned Trivy and HIGH/CRITICAL gate:

| Option | Built | HIGH/CRITICAL | Notes |
|---|---|---|---|
| 1. **Keep Ubuntu chiseled, wait** | 2026-12-08 | 1 | Releases blocked for an unknown time |
| 2. **Azure Linux 3.0 distroless** (`aspnet:10.0-azurelinux3.0-distroless-extra`) | 2026-12-09 | **0** | Microsoft maintains both the OS and .NET. Same non-root user (UID 1654), port and no-shell design as chiseled |
| 3. **Alpine** (`aspnet:10.0-alpine-extra`) | 2026-12-08 | 3 (busybox) | Also a different C library (musl), which 0013 already ruled out |
| 4. **Chainguard** (`cgr.dev/chainguard/aspnet-runtime`) | 2026-12-10 | 0 | The free `latest` tag is already .NET 11 (we stay on .NET 10 LTS, ADR 0007); pinned versions need a paid plan; another vendor in the supply chain |
| 5. **Build and maintain our own image** (Ubuntu's `chisel` tool, or full Ubuntu with `apt-get upgrade`) | — | 0 | Fixes it at once, but we'd own a scheduled rebuild for ever; full Ubuntu also brings back a shell, a package manager and far more packages |

## Decision

Use `mcr.microsoft.com/dotnet/aspnet:10.0-azurelinux3.0-distroless-extra`, pinned by digest, as the runtime base. Everything else in ADR 0013 stands: multi-stage build, non-root user, no shell, no package manager, ICU and time zone data included, digest pinning, Dependabot updates.

## Consequences

- Releases were unblocked the same day. Our built image scanned with **no findings at any severity** (13 OS packages), against 41 (1 HIGH, 39 MEDIUM, 1 LOW) for the Ubuntu chiseled image.
- One vendor, Microsoft, ships both the OS packages and .NET, so an OS fix doesn't wait on a second vendor's rebuild.
- Verified before switching: the image builds, passes the CI smoke check (CI-02), runs under Docker Compose against SQL Server 2022 (health ready, token sign-in, contract queries through EF Core) and passes the Trivy gate.
- The runtime distro (Azure Linux) differs from the SDK build image (Debian). .NET publishes portable output, so this doesn't matter, but it's worth knowing when debugging.
- Azure Linux is less familiar than Ubuntu outside Azure. It's still a Microsoft-supported, general-purpose distribution.
- Switching back is a one-line change in the Dockerfile. If Ubuntu chiseled turns out to be patched faster over time, revisit; Dependabot PRs and Trivy results for both are the evidence.
- The lesson for base images: choose by how quickly the maintainer ships OS fixes, not only by size.
