# 0002. Use Azure SQL (free offer) in Azure and SQL Server 2022 locally

- **Status:** Accepted
- **Date:** 2026-11-24 (updated 2026-12-14: dev and prod bill over the allowance instead of pausing)
- **Related:** §5, DB-04, OPS-06, NFR-02

## Context

The app needs a relational database in each environment. The schema is relational: contracts, approvals, an audit trail and identity tables, with constraints that tests can check. The stack is C#, so EF Core is the natural data layer. Cost needs to stay near zero.

## Options considered

1. **A database in a container next to the app.** Free, but I'd own backups and patching, and Container Apps isn't built for stateful workloads.
2. **Azure Database for PostgreSQL.** Good, but it has no permanent free tier that fits three environments.
3. **Azure SQL Database free offer.** Up to 10 serverless databases per subscription, each with 100,000 vCore-seconds of compute and 32 GB of storage per month, free for the life of the subscription.

## Decision

Use one Azure SQL free-offer database per environment. Run SQL Server 2022 in a container for local development and CI, so the engine and dialect match.

When a database's monthly allowance runs out:

- **QA pauses** until next month (`AutoPause`). Load tests are the likeliest cause, and QA can wait.
- **Dev and prod bill** for the extra (`BillOverUsage`). Prod is what visitors use, and dev follows every merge, so neither should stop for the rest of the month. A budget on the subscription caps the risk.

## Consequences

- The database costs $0 within the allowance, and dev, QA and prod have identical schemas (DB-04).
- Integration tests run against the real engine, not an in-memory substitute. (That layer was never built: [0022](0022-no-integration-test-layer.md). The API and UI tests run against the real Azure SQL engine instead.)
- **Auto-pause:** after a period of inactivity the database pauses and takes time to resume. The app retries the connection for up to 90 seconds at startup, and `/health/ready` returns 503 until the database is reachable (OPS-06).
- About 28 hours of active compute per database per month. A heavy load test can use a noticeable share, so load tests run against QA only, and not on every commit.
- Revisit if the allowance runs out regularly. Upgrading to paid serverless is a configuration change, not a migration.
