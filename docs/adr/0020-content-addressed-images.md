# 0020. Decide whether to build an image by whether one exists for the app's content

- **Status:** Accepted
- **Date:** 2026-12-17
- **Related:** CI-04, CI-07, CI-08, DEP-01, [0004](0004-promote-one-image-digest.md), [0006](0006-use-ghcr.md), [0016](0016-separate-promotion-workflows.md)

## Context

CI-07 builds an image only when something that goes into it changed, so docs, test, workflow and infrastructure changes get no new image, version or deploy. The other half of the goal is that **every app change on `main` reaches dev**. CI-07 decides by comparing the commit with a base commit, and every choice of base so far has been a stand-in for the question we actually care about: *has an image already been published for this version of the app?*

- **Previous tip of `main`:** assumes every commit's run ran and published. On 2026-12-17 a run was rejected as an invalid workflow file, the next push changed only a workflow, and the API-02 fix was never built.
- **Last successful CI run on `main`** (`1db699f`): assumes a successful run published an image. That fails when the success was a run that skipped the image, or a manual run, which builds but never publishes (CI-04). The first run under this rule compared with exactly such a run and skipped the API-02 fix again.

Every stand-in has its own edge cases, and each fix only moved the gap somewhere else. The registry already knows the answer, so CI should ask it.

## Options considered

1. **Keep a base commit and refine which runs count** (push runs only, or let manual runs publish). Small change, but it is still a stand-in, still depends on the Actions API, and still can't repair a run that has already gone wrong.
2. **Compare with what dev runs.** Ties CI to dev being up. A docs-only push could undo a deliberate rollback on dev. It can't serve pull requests.
3. **Walk back through `main`'s history to the nearest commit with a published image**, then diff with it. Correct, but it means one registry lookup per commit walked back, and more code to get the same answer as option 4.
4. **Content-addressed images.** Hash the image inputs and tag each published image with that hash. CI builds when no image with that tag exists, and skips when one does.

## Decision

Option 4.

- **Content key:** a SHA-256 of `git ls-tree HEAD` over the image inputs, which lists the git object IDs of exactly the files the Dockerfile copies (`scripts/ci/image-inputs.sh`, now the one list of inputs). It changes only when the app's inputs change, and it is the same on every machine and in every run.
- **Tagging:** a published image is tagged `content-<key>` as well as with the commit SHA (and, since spec 0.37, its version: DEP-09).
- **Build rule:** CI builds the image when no `content-<key>` image exists in GHCR. This applies to pushes, pull requests and manual runs alike, so there is no base commit and no run-history lookup. If the registry lookup fails, CI builds anyway.
- **Publishing:** manual runs on `main` publish like pushes; pull requests still never publish. A manual run that finds the image missing repairs the gap.
- **Rebuilding on purpose:** a manual run of CI has a `force` input that builds even when the image exists. The new image replaces the old one under the content tag.
- **Deploying to dev:** `deploy-dev.yml` follows successful pushes and manual runs on `main`. If the run published an image, it's tagged with the run's commit SHA, and dev gets it. If not, and the commit changed the image inputs since its parent, its content already had an image (a revert), and dev gets that one, found by its content tag. A commit that changes nothing in the image deploys nothing, so a deliberate rollback on dev stays in place.

## Consequences

- **Self-healing:** a failed, rejected, cancelled or dropped run can't leave an app change unpublished. The next run of any kind sees that the image is missing and builds it. The API-02 fix gets published by the first run after this change, with no special step to recover it.
- **Simpler:** no Actions API, no `actions: read`, and no special case for pull requests. CI needs `packages: read` to check GHCR, which the dev deploy already uses.
- **Build once, promote one digest (0004) still stands.** It is stricter now: one image per *app content*, not one per commit. QA and prod still deploy by digest.
- **An image keeps the version and commit it was built with.** If a revert brings back content that already has an image, `/version` reports the original build's version and commit, not the revert's. That is accurate (it is that build), but anything that compares `/version`'s commit with the tip of `main` has to allow for it.
- **Changes in `ci.yml` itself aren't in the hash**, as today. That covers build arguments, the Trivy version and the smoke check. Changing those means a forced run to rebuild with them.
- **Remaining gap (accepted):** if the run for a *revert* fails and the next push changes nothing in the image, dev keeps the newer build. CI won't catch this, but it is rare and visible on dev's `/version`. The fix is a manual dev deploy with the digest, or a forced run.
- **Testing:** `scripts/ci/test-image-changes.sh` runs the real CI and dev-deploy steps against a scratch repo with a fake registry. It covers 16 cases: for CI, new content, existing content, a failed run before this one, a revert, a forced run, a failed lookup, and pull requests; for the dev deploy, a published image, docs-only commits, a revert, a revert with no image, a failed lookup, and a manual deploy.
- **What would make us revisit this:** GHCR retention starting to delete images (the only effect is extra rebuilds), or moving to a registry that can't be queried by tag cheaply.
