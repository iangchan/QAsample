# ContractHub

A contract lifecycle management app, built as the **system under test** for a QA automation and DevOps portfolio.

The business rules were chosen to be worth testing:
- a state machine with role-based transitions
- separation of duties
- a value threshold that requires a second approver
- time-dependent renewals and expiry
- optimistic concurrency
- an append-only audit trail

Every rule has a requirement ID in the [specification](docs/specification.md), so tests can trace back to it.

## Status

| Phase | Scope | Status |
|---|---|---|
| 1 | App, containers, unit tests | ✅ Done |
| 2 | CI on GitHub Actions (build, scan, test, publish image) | Planned |
| 3 | Azure infrastructure with Terraform, deploy to dev | Planned |
| 4 | QA and prod environments, promotion with manual gates | Planned |
| 5 | API tests (Bruno CLI) and UI tests (Playwright C#), test reporting | Planned |
| 6 | Load tests (JMeter), security and accessibility scans, Prometheus/Grafana | Planned |

## Tech stack

| Area | Choice |
|---|---|
| App | ASP.NET Core 10 (MVC + REST API), C# |
| Data | Azure SQL / SQL Server 2022, EF Core migrations |
| Auth | ASP.NET Core Identity (cookies for the UI, JWT bearer for the API), role-based access control |
| Containers | Multi-stage Dockerfile, chiseled non-root runtime image, Docker Compose |
| Unit tests | xUnit v3 on Microsoft Testing Platform |
| API tests | Bruno CLI *(Phase 5)* |
| UI tests | Playwright for .NET *(Phase 5)* |
| Load tests | Apache JMeter *(Phase 6)* |
| Infrastructure | Terraform on Azure Container Apps *(Phase 3)* |
| Observability | Prometheus + Grafana *(Phase 6)* |

## Architecture

```mermaid
flowchart LR
    UI["MVC controllers<br/>(web UI)"] --> App
    API["API controllers<br/>/api/v1"] --> App
    Job["Daily job<br/>(scheduled)"] --> App
    App["Application<br/>use cases, permissions"] --> Domain["Domain<br/>state machine, business rules"]
    Infra["Infrastructure<br/>EF Core, Identity, clock"] --> App
    Infra --> DB[(SQL Server)]
```

- **Domain** holds every business rule and has no framework dependencies.
- **Application** holds the use cases and permission checks. The web UI and the API call the *same* use cases, so API and UI tests exercise identical rules. Admin features are web-UI only, and there is deliberately no Admin API.
- **Infrastructure** provides the database, Identity and the clock.
- **Web** is the composition root: MVC screens, REST API, health and version endpoints, and test hooks.

The reasoning behind each major choice (hosting, promotion, test tools and more) is in the [architecture decision records](docs/adr/README.md).

## Run it locally

You need Docker or Podman with Compose, and about 3 GB of free RAM: SQL Server is capped at 2 GB (its minimum) and the app at 1 GB.

```bash
docker compose up --build
```

Then open http://localhost:8080. The database is migrated and seeded on first start, which takes about 30 seconds while SQL Server boots.

### Demo accounts

All seeded users share the local password `LocalOnly-Pa55phrase!`. It's defined in [compose.yaml](compose.yaml) and is local-only.

| User | Roles |
|---|---|
| `viewer1`, `viewer2` | Viewer |
| `author1`, `author2` | Author |
| `reviewer1`, `reviewer2` | Reviewer |
| `approver1`, `approver2` | Approver |
| `admin1`, `admin2` | Admin |
| `author.approver` | Author + Approver (for separation-of-duties tests) |
| `inactive.user` | Author, deactivated |

### API quick start

Get a token:

```bash
curl -s -X POST http://localhost:8080/api/v1/auth/token -H "Content-Type: application/json" -d '{"userName":"author1","password":"LocalOnly-Pa55phrase!"}'
```

Then call the API with the `accessToken` from the response:

```bash
curl -s http://localhost:8080/api/v1/contracts -H "Authorization: Bearer <accessToken>"
```

The OpenAPI description is at http://localhost:8080/openapi/v1.json, with Swagger UI at http://localhost:8080/swagger. Both are disabled in production.

### Test hooks

In dev and QA, `/api/test/*` endpoints reset data, load scenarios, move the application clock and run the daily job on demand. They require the `X-Test-Key` header (`local-test-key` locally) and don't exist in production. See [spec §10.3](docs/specification.md).

Reset to the baseline dataset:

```bash
curl -X POST http://localhost:8080/api/test/reset -H "X-Test-Key: local-test-key"
```

Jump 40 days ahead:

```bash
curl -X PUT http://localhost:8080/api/test/clock -H "X-Test-Key: local-test-key" -H "Content-Type: application/json" -d '{"advanceDays":40}'
```

Run the daily job (activate, renew, expire, notify):

```bash
curl -X POST http://localhost:8080/api/test/jobs/daily -H "X-Test-Key: local-test-key"
```

## Unit tests

With a local .NET 10 SDK:

```bash
dotnet test --solution ContractHub.slnx
```

Without one, the same command runs in the SDK container:

```bash
scripts/dotnet.sh test --solution ContractHub.slnx
```

Tests are tagged with the requirement they cover, e.g. `[Trait("Requirement", "BR-03")]`.

## Repository layout

```text
src/
  ContractHub.Domain/          business rules, no dependencies
  ContractHub.Application/     use cases, permissions, audit, daily job
  ContractHub.Infrastructure/  EF Core, migrations, Identity, clocks, seed data
  ContractHub.Web/             MVC UI, REST API, health/version, test hooks
tests/
  ContractHub.UnitTests/       Domain and Application unit tests
docs/
  specification.md             requirements with IDs
  adr/                         architecture decision records
scripts/
  dotnet.sh                    run the .NET SDK in a container
```

## How this was built

The specification and application code were drafted with an AI coding assistant (Claude Code) under my direction, and reviewed by me. The test automation and delivery pipeline are the focus of this portfolio and are my own work.

## License

[MIT](LICENSE)
