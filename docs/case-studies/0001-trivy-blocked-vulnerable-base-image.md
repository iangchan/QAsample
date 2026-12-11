# Case study 0001: the pipeline blocked a vulnerable image before it was published

> **Date:** 2026-12-10 · **Status:** resolved 2026-12-11 by changing base image (see [Resolution](#resolution))
> **Evidence:** [CI run 48467369994](https://github.com/iangchan/QAsample/actions/runs/48467369994) · [saved Trivy report](evidence/0001/trivy-report.json) · commit `bfe26a0`

## Summary

A routine push to `main` (a product rename) built a container image that compiled, passed all 170 unit tests and passed its smoke check. The pipeline still refused to publish it. The image security scan found a **HIGH** severity vulnerability in glibc, inherited from Microsoft's .NET base image. The scan step failed the job, every step after it was skipped, and the image never reached the registry, let alone an Azure environment.

Nothing in our code or Dockerfile had changed. The same base image had passed the same scan three days earlier. What changed was the world: the vulnerability became public between the two runs, and the scan's daily-updated vulnerability database caught it.

## What happened

| When (UTC) | Event |
|---|---|
| 2026-11-27 | Base image pinned by digest (`aspnet:10.0-noble-chiseled-extra@sha256:42b64e9b…`), per [ADR 0015](../adr/0015-pin-ci-dependencies.md) |
| 2026-12-07 02:15 | [Run 47734411432](https://github.com/iangchan/QAsample/actions/runs/47734411432) (a Dependabot PR) scans the same base image: **passes** |
| 2026-12-10 03:50 | Push of `bfe26a0` to `main` starts [run 48467369994](https://github.com/iangchan/QAsample/actions/runs/48467369994) |
| 03:5x | Build and unit tests: **pass** (170/170). Image build and smoke check: **pass** |
| 03:54:14 | Trivy scan: **fails** with 1 HIGH finding. GHCR login, publish and summary steps: **skipped** |
| 03:54:14 | Full JSON report uploaded as the `trivy-report` artifact (kept even though the scan failed) |

### The finding

| Package | Vulnerability | Severity | Installed | Fixed in |
|---|---|---|---|---|
| `libc6` (glibc) | CVE-2026-136270 | HIGH | 2.39-0ubuntu8.12 | 2.39-0ubuntu8.13 |

The full report also lists 39 MEDIUM and 1 LOW findings in OS packages (gcc runtime libraries, OpenSSL, ICU). Those are recorded but don't fail the build. The application's own NuGet dependencies had **zero** findings.

## Why the pipeline caught it

The relevant controls, all in [`.github/workflows/ci.yml`](../../.github/workflows/ci.yml) (CI-01 to CI-06 in spec §10.5):

1. **Scan before publish.** The image job runs in a fixed order: build → smoke check → **scan** → log in to GHCR → push. The registry credentials are only used after the scan passes, so a failing scan can't leak an image.
2. **A severity gate, not just a report.** Trivy runs twice: once writing a full JSON report (all severities, for the record), once with `--severity HIGH,CRITICAL --exit-code 1` as the gate.
3. **Fresh vulnerability data on every run.** Trivy downloads the current vulnerability database each time. A pinned base image is reproducible, but it isn't frozen in safety: the same bytes that passed on Dec 7 failed on Dec 10.
4. **Evidence kept on failure.** The report upload runs with `if: ${{ !cancelled() }}`, so the reason for a block is always available to whoever investigates.
5. **Pinned, trusted scanner.** Trivy itself runs from an image pinned by version and digest ([ADR 0015](../adr/0015-pin-ci-dependencies.md)), so the security tool can't be swapped out underneath the pipeline.

## Investigation

- **Is it our code?** No. The finding is in an OS package of the base image. The app's dependency scan was clean.
- **Can we patch it ourselves?** No. Chiseled images contain no package manager or shell, by design (they are much smaller and have far fewer packages to attack). Fixes arrive only through a new base image from Microsoft.
- **Is a fixed base image available?** Not yet. Microsoft's newest build of the tag (published 2026-12-08, digest `ec3eec86…`) was scanned with the same pinned Trivy and still contains `libc6` 2.39-0ubuntu8.12. Ubuntu had shipped the fix, but Microsoft hadn't rebuilt on it yet.
- **Exploitability** in this container was not assessed as part of the block. The gate is deliberately severity-based: it stops first and asks questions after.

## Resolution

Two options were considered:

1. **Time-limited risk acceptance.** A `.trivyignore.yaml` entry for this one CVE, with a written justification and an expiry date. When it expires, the gate turns back on by itself.
2. **Wait for the upstream fix.** Change nothing, and move the base image pin once Microsoft publishes an image with `libc6` 2.39-0ubuntu8.13.

**Decision (2026-12-10): wait for the upstream fix.** Nothing is deployed yet, so holding the release costs only time: the first Azure deployment waits until a clean image exists. Accepting the risk would have published a known-vulnerable image for no urgent reason. The gate stays exactly as it is.

**Revised (2026-12-11): change base image.** A day later Microsoft's Ubuntu chiseled image still hadn't been rebuilt with the fix. Rather than keep waiting, or weaken the gate, alternative base images were scanned with the same pinned Trivy and gate:

| Base image | HIGH/CRITICAL |
|---|---|
| Ubuntu chiseled (current) | 1 |
| Azure Linux 3.0 distroless | **0** |
| Alpine | 3 |
| Chainguard | 0, but .NET 11 only on its free tier |

Azure Linux 3.0 distroless was chosen ([ADR 0017](../adr/0017-azure-linux-distroless-runtime.md)): Microsoft maintains both its OS packages and .NET, so an OS fix doesn't wait on a second vendor. Before switching, our image was built and verified locally: CI smoke check, Docker Compose against SQL Server, and the Trivy gate, which found **no vulnerabilities at any severity**, against 41 on Ubuntu chiseled.

The gate was never weakened: the fix was to remove the vulnerable dependency, not to ignore it.

**Outcome (2026-12-11):** [CI run 48719488998](https://github.com/iangchan/QAsample/actions/runs/48719488998) on commit `e62e858` passed every stage, including the Trivy gate, and published the first ContractDemo image: `ghcr.io/iangchan/contractdemo@sha256:9151a2cc194c51b6d50ab1dcf585cd45c7274af34d7a66ab0fe9f5eb39800dad`. Time from block to a clean, published image: about 25 hours, with no exception to the gate.

## What this demonstrates

- **Shift-left security:** a vulnerability was stopped at build time, before any registry, environment or user saw the image.
- **Defence that keeps working without code changes:** the block came from new vulnerability data, not from anything we committed.
- **Supply-chain awareness:** most risk in a container image comes from layers you didn't write. Pinning gives reproducibility; scanning on every build gives currency. You need both.
- **Auditable decisions:** the block, the evidence and the response are all recorded and traceable.
- **Revisiting a decision with evidence:** "wait for upstream" was reasonable on day one. When it stopped being reasonable, alternatives were measured with the same gate, rather than chosen by opinion.

## Gaps and follow-ups

- **Scanning only happens at build time.** A CVE published after an image is deployed wouldn't be caught by this job. A scheduled rescan of the deployed image digests would close the gap (planned for a later phase).
- **GitHub deletes run artifacts after 30 days** and logs after 90, which is why the report is saved in [`evidence/0001/`](evidence/0001/).
