# 0007. Build a layered ASP.NET Core 10 app with an MVC UI and REST API

- **Status:** Accepted
- **Date:** 2026-11-26 (.NET version confirmed 2026-11-27)
- **Related:** §2, ARCH-01, ARCH-03, ARCH-04

## Context

The app exists to be tested. It needs business rules worth testing, a web UI for Playwright and a REST API for Bruno. Both interfaces must enforce the same rules, so a defect shows up the same way in each. The test code is C# (Playwright for .NET), and the hosting is Azure.

## Options considered

1. **React front end with a .NET API.** The most common setup in job postings, but it means two languages and a build toolchain that adds nothing to the testing story.
2. **ASP.NET Core MVC (server-rendered Razor views) plus API controllers.** One language and one deployable unit. Server-rendered HTML also gives the most stable Playwright tests.

## Decision

Build ASP.NET Core MVC with API controllers on **.NET 10 (LTS)**, split into four projects:

- **Domain:** business rules
- **Application:** use cases and permission checks
- **Infrastructure:** EF Core, Identity and the clock
- **Web:** controllers, views and startup

MVC and API controllers call the same Application use cases (ARCH-01).

## Consequences

- The UI and API share the same rules, so a Bruno test and a Playwright test checking the same rule should always agree.
- Domain and Application have no framework dependencies, so unit tests run in memory with no database.
- Every entity carries an `OrganizationId` from the start (ARCH-03), so multi-tenancy can be added without reworking the schema.
- Schema changes are EF Core migrations, applied by the pipeline before traffic shifts (ARCH-04). Migrations must be **backward-compatible**, because during a blue/green deploy the old and new revisions share one database. The app can also migrate itself at startup, but only when `Database__MigrateOnStartup` is set, which is for local development.
- .NET 10 is supported until November 2028. .NET 11 (STS) shipped in November 2026, and the next LTS (.NET 12) is the planned upgrade.
- A React front end can be added later on top of the existing API, without changing the back end.
