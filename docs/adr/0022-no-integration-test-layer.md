# 0022. Don't build a separate integration-test layer for now

- **Status:** Accepted. Replaces the integration row of [0011](0011-test-tooling.md).
- **Date:** 2026-12-19
- **Related:** §2 (test layers), NFR-07, CI-11, CT-01, CT-05, DB-10, ARCH-03, §5.3 (CHECK constraints), [0002](0002-use-azure-sql-free-offer.md), [0011](0011-test-tooling.md)

## Context

[0011](0011-test-tooling.md) planned four automated test layers. Three exist: unit tests (xUnit), API tests (Bruno) and UI tests (Playwright). The fourth, integration tests with xUnit and Testcontainers, running the API in-process against a throwaway SQL Server container on every push, was never built. The spec, this ADR log and NFR-07 still described it as if it were coming.

Before building it, each risk it was meant to cover was checked against the tests that already run:

| Risk | Already covered by |
|---|---|
| Migrations don't apply to a real database | CI fails if the model changes without a migration (CI-01). Every push to `main` applies the migrations to dev's Azure SQL within minutes. The schema has had one migration since Phase 1. |
| Concurrent edits aren't rejected (CT-05) | Bruno's `contracts/edit-and-concurrency` folder: edits with a stale, missing or malformed `If-Match`, and a delete with a stale one, against Azure SQL on QA before every prod release. |
| Search, filters, sorting and paging break as SQL | Playwright's `contract-search` and `contract-search-text-and-sort` specs and Bruno's search and paging requests (`contracts/visibility`), against Azure SQL, which is closer to prod than a container. |
| A CHECK constraint (§5.3) is wrong, so bad data gets past both layers | Nothing tests the constraints directly, since Bruno and Playwright can't get past the app's validation. That validation is tested at every layer, so bad data needs two failures at once. |
| Two simultaneous creates get the same reference number (CT-01) | Nothing creates contracts at the same moment. The counter takes a lock (`HOLDLOCK`), and a unique index on the reference number means a clash fails the save instead of storing a duplicate. |
| One organization sees another's contracts (DB-10) | Nothing, but there is only one organization and no way to create another (ARCH-03), so no user can hit it today. |

The original plan also ran full API flows in-process. Bruno already runs those flows against the real deployed app, so repeating them would only add earlier feedback on the same checks.

## Options considered

1. **The full layer as planned.** In-process API flows plus database checks, on every push. Finds a broken query or migration a few minutes earlier than the dev deploy does, and would count toward the coverage report (CI-11). But most of its tests repeat what Bruno and Playwright already check against the real database, and it adds a project, a CI job, and a container engine reachable from the SDK container to run locally.
2. **A slim, database-only layer.** Migrations, CHECK constraints, concurrency and the trickier queries. Smaller, but the table above shows only the CHECK constraints and simultaneous reference numbers are real gaps, and both already have a second safety net.
3. **Two targeted tests** for the two real gaps: CHECK constraints rejecting bad rows, and reference numbers under simultaneous creates. Small, and it would show Testcontainers in the portfolio, but they would guard against failures that are unlikely and already contained.
4. **No integration layer for now**, recording why, and naming what would bring it back.

## Decision

Option 4: don't build an integration-test layer for now. The unit, API and UI layers already cover the risks it was meant for, and the API and UI layers do so against the real Azure SQL engine. The two gaps left are small and each has a second safety net. They're recorded here so they aren't forgotten.

Tests should be added where they find failures nothing else would, not to fill out a layer diagram.

## Consequences

- One fewer project and CI job to maintain, and no container engine to wire into local test runs.
- Coverage (NFR-07, CI-11) comes from unit tests only. The Web and Infrastructure layers show about 1% there, because the API and UI suites that cover them don't feed the coverage report. That's expected, not neglect.
- A broken query or migration is found when it reaches dev, a few minutes after the push, rather than in CI before the image is built.
- The CHECK constraints and the reference-number lock are unverified by any test. A wrong constraint would go unnoticed until the app's validation also failed.
- **Revisit** when any of these happen: a second organization becomes possible (DB-10 becomes a real security boundary), the schema starts changing often, data access appears that Bruno and Playwright can't reach (raw SQL, stored procedures, bulk jobs), or a bug escapes that a database-level test would have caught. Options 2 and 3 are the starting points, and 3 is worth doing sooner if Testcontainers becomes important for the portfolio.
