# ContractDemo — Specification

> **Status:** Draft v0.64 · **Last updated:** 2026-12-23
> **Product name:** ContractDemo, also used for the code projects and namespaces (`ContractDemo.*`). The earlier working name was ContractHub.

ContractDemo is a small contract lifecycle management application. It exists to be the **system under test** for a QA automation and DevOps portfolio, so its business rules are deliberately chosen to be *testable*: state transitions, role-based permissions, separation of duties, time-dependent behaviour, and an auditable history.

Every requirement has an ID (e.g. `LC-03`). Tests reference these IDs so coverage can be traced from requirement to test to report.

---

## 1. Scope

### 1.1 In scope — MVP

- User accounts with role-based access control (RBAC)
- Contract create / edit / view / soft-delete
- Contract lifecycle state machine with review and approval workflow
- Separation-of-duties rules and value-based approval thresholds
- Automatic activation, expiry and renewal driven by dates
- In-app notifications for contracts nearing expiry
- Append-only audit trail
- Search, filtering, sorting and pagination
- REST API (documented with OpenAPI) and a server-rendered MVC web UI
- Operational endpoints: health, version, metrics
- Test-only hooks (data seed/reset, controllable clock, job trigger) in non-production environments

### 1.2 Phase 2 (designed for, not built in MVP)

- Multi-tenancy (organizations with strict data isolation)
- Contract versions and amendments, with version diff
- Document attachments (Azure Blob Storage)
- Full-text search
- Email notifications: each in-app notification (§9.3 Notifications) also sent by email, through a sender behind an interface so only configuration changes per environment. Mailpit catches the mail locally and in dev/QA, where the E2E tests read it through Mailpit's API; prod uses a real provider (e.g. Azure Communication Services Email). Until then, notifications are in-app only

### 1.3 Out of scope

Payments, e-signatures, SMS delivery, rich-text editing, real-time updates, multiple currencies, localisation, self-service registration, SSO / external identity providers.

---

## 2. Architecture overview

| Layer (project) | Responsibility | May reference |
|---|---|---|
| `ContractDemo.Domain` | Entities, value objects, lifecycle state machine, business rules. No framework dependencies. | — |
| `ContractDemo.Application` | Use cases (commands/queries), authorization policies, interfaces (`IClock`, repositories) | Domain |
| `ContractDemo.Infrastructure` | EF Core + Azure SQL, ASP.NET Core Identity, clock implementations, background job runner | Application, Domain |
| `ContractDemo.Web` | MVC controllers and Razor views (UI), API controllers (`/api/v1`), middleware, DI composition root | all |

Test layers:

| Layer | Tool | Runs against | When |
|---|---|---|---|
| Unit | xUnit v3 (`UnitTests`) | Domain and Application, in memory | Every PR and push (CI-01) |
| API functional | **Bruno CLI** (collection in `tests/api/`) | A deployed environment over HTTP | After every QA promotion, before Playwright, so part of the prod gate (DEP-10); against dev by hand. The `smoke` requests run against every new prod version (DEP-04) |
| UI end-to-end | **Playwright TypeScript** (`@playwright/test`, in `tests/ContractDemo.E2E/`; [ADR 0018](adr/0018-playwright-typescript.md)). Expects the build recorded in its environment file (DEP-08) | A deployed environment through the browser | After deploy to QA |
| Load | **Apache JMeter** (test plans in `tests/load/`) | QA | By hand (before a release, or after a change that could affect speed) and every Sunday. Reports only: not part of the prod gate |
| Security scan | **OWASP ZAP** baseline scan (`tests/security/`) | The web UI of a deployed environment | After Playwright, in the same QA test run, so part of the prod gate (SEC-01) |

There is no separate integration-test layer ([ADR 0022](adr/0022-no-integration-test-layer.md)). One was planned (xUnit + Testcontainers, the API in-process against a SQL Server container), but the API and UI layers already exercise the real Azure SQL engine for the risks it was meant to cover. The two gaps left, the `CHECK` constraints (§5.3) and reference numbers under simultaneous creates (CT-01), each have a second safety net. ADR 0022 lists what would bring the layer back.

The Bruno collection is plain-text YAML (Bruno's OpenCollection format, its default since v3.1) versioned with the code, with one environment file per environment. Each request is named for the requirement it checks (e.g. `LC-02 …`), and every folder creates the contracts it needs, so the collection never moves the clock and can share an environment with the Playwright suite. Before a run, the runner (`tests/api/run.mjs`) resets the data to the baseline through the test hook, as the Playwright setup does, so the collection doesn't depend on data another suite left behind; prod has no test hooks and keeps its demo data. Until 0.46 it relied on that, and failed on a freshly rebuilt QA ([case study 0011](case-studies/0011-qa-teardown-and-rebuild-drill.md)). A collection-wide test checks API-02 on every error response. A security folder sends SQL injection payloads (tautologies, UNION, stacked queries, a time delay, LIKE wildcards) through every text input that reaches the database and checks the outcome: results contain the text literally, typed inputs reject it, nothing slows down or changes. It also checks mass assignment, unsigned (`alg: none`) tokens and OPS-07 headers. Secrets reach Bruno as overrides of secret environment variables, which Bruno masks in its reports, and tokens are fetched by a script rather than by a reported request, so no report contains a password, key or token. Requests tagged `smoke` change nothing and sign nobody in; they are all that runs against prod, after every prod promotion (DEP-04), including TH-02 and DM-01. The Bruno CLI writes JUnit and HTML results.

JMeter test plans (`.jmx`) are versioned in `tests/load/`, and the Load test workflow runs them in non-GUI mode through `tests/load/run.sh`, which works the same way locally. It resets QA's data, then runs a smoke check (one author signs in and creates one contract) and stops if that fails. Then it seeds the `large-dataset` scenario and warms the app up for a minute (not counted), stopping if the warm-up mostly failed, so a broken setup costs a minute rather than a full run of failures. Then it runs two plans:

- **LT-01** **Contract list under load** (`contract-list.jmx`, NFR-01): 50 users with no pause between requests, the heaviest load 50 users can make, ramping up over 60 seconds and then at full load for 5 minutes. Each request is one of ten searches chosen at random: the first page, status and type filters, counterparty, text and reference-number searches, a value range, 100 to a page, page 150, and expiring soon. Users sign in as eight seeded accounts across the roles, so drafts are filtered as for real users (RB-04). Only requests after the ramp-up count toward the target. The first runs missed the target because QA's database ran out of processor, not the app ([case study 0012](case-studies/0012-load-test-found-database-limit.md); after the tenant-filter fix, p95 1,852 ms with 35% more requests, [case study 0014](case-studies/0014-tenant-filter-and-a-staged-release.md)).
- **LT-02** **Simultaneous creates** (`concurrent-creates.jmx`, CT-01): 30 authors create a contract at the same moment, three rounds. Every create must succeed and no reference number may repeat.

Afterwards the runner resets the data to the baseline, even if a step failed, and `tests/load/check_results.py` compares the results with the targets, writes them to the job summary, and fails the run if one is missed. The run keeps JMeter's HTML reports and raw results as an artifact. Load tests report and don't gate: a slow run can come from the network or a waking database rather than the code, so the prod gate (DEP-03) doesn't look at them, and they don't run on every change, since a run takes about 10 minutes, uses part of the database's free monthly allowance, and needs QA to itself (it shares the deploy and test runs' lock). Each account signs in once, and its token is shared by its users, so the run stays far under AUTH-06's sign-in limit. Results never contain request or response bodies or headers, so no password or token reaches a report; the seed password reaches JMeter in a properties file only the run's user can read, never on a command line. The plans use only JMeter's own elements and functions, no Groovy scripts: JMeter 5.6.3's Groovy can't run on Java 25. Prod is never load-tested.

- **SEC-01** **ZAP baseline scan** (NFR-03): `tests/security/zap-baseline.sh` signs in to the web UI as `viewer1`, the way a browser does (the sign-in form, its anti-forgery token, the sign-in cookie), and stops if that fails. It then runs ZAP's baseline scan in ZAP's official container, pinned by digest: about a minute of crawling from the home page with the sign-in cookie on every request, then ZAP's passive checks on every response (headers, cookies, information leaks). Nothing is attacked, and the crawler submits no POST forms; every action that changes data is a POST, so the scan changes nothing and needs no data reset. `tests/security/check_zap.py` fails the run on any high-risk finding, and on any finding from a rule set to FAIL in `tests/security/zap-rules.tsv`, which is how a fixed finding is kept from coming back (the cookie flag in AUTH-02). Other medium and low findings are listed in the job summary as warnings, to fix or to ignore in `zap-rules.tsv` with a written reason. The password goes to curl on its standard input and the cookie reaches ZAP in a settings file only the run can read, deleted straight after; the checker also removes any copy of either from the reports before they're kept. It runs last in the environment test run (DEP-10), so the prod gate (DEP-03) needs it. Pages only an Admin can open aren't scanned yet, and the API is covered by Bruno's security folder, not ZAP.
- **SEC-02** **Stored XSS:** text saved through the contract form (title, counterparty, description) is shown as text wherever it appears: the contract's page, the contract list, the dashboard, the edit form's fields and the admin audit log. A Playwright test (`tests/security/stored-xss.spec.ts`) saves HTML and script payloads that each carry a `data-xss` attribute, and fails if any page contains an element with it. That doesn't depend on the content security policy (OPS-07), which would stop an injected script from running even if the text weren't encoded.

Key decisions (the reasoning is in the [ADRs](adr/README.md)):

- **ARCH-01** Business rules live only in Domain/Application, and controllers stay thin. **Contract** use cases are shared by the MVC and API controllers, so Bruno and Playwright tests exercise identical rules. **Admin** use cases (user management, roles, global audit log) are wired only to MVC controllers (RB-08). Their rules still live in Application, so they're covered by unit and Playwright tests, but not by Bruno.
- **ARCH-02** All "current time" comes from `IClock`. Nothing calls `DateTime.UtcNow` directly.
- **ARCH-03** Every entity carries an `OrganizationId` from day one (single seeded organization in MVP) so multi-tenancy is an additive change.
- **ARCH-04** Schema changes are EF Core migrations, applied by the deployment pipeline before traffic shifts.
- **ARCH-05** Configuration comes from environment variables / Key Vault only. The same container image runs in every environment.

---

## 3. Roles and permissions

### 3.1 Roles

| Role | Purpose |
|---|---|
| **Viewer** | Read-only access to non-draft contracts |
| **Author** | Creates and edits contracts, submits them for review |
| **Reviewer** | Checks submitted contracts; returns them for changes or forwards for approval |
| **Approver** | Approves or rejects contracts; terminates and renews active contracts |
| **Admin** | Manages users and roles; reads the full audit log. **Has no contract-workflow powers unless also assigned the relevant role.** |

- **RB-01** A user may hold multiple roles. Every user has at least one role.
- **RB-02** Permissions are the union of the user's roles, *then* constrained by separation-of-duties rules (§6.1).
- **RB-03** Authorization is enforced server-side on every API and UI action. Hiding a button in the UI is never the only control.
- **RB-04** A request for a contract the user is not allowed to see returns **404** (not 403), so its existence is not disclosed.

### 3.2 Permission matrix

✅ allowed · ⛔ denied · 🔸 allowed with conditions (see notes)

| Action | Viewer | Author | Reviewer | Approver | Admin |
|---|---|---|---|---|---|
| View non-draft contracts | ✅ | ✅ | ✅ | ✅ | ✅ |
| View draft contracts | ⛔ | 🔸 own only | ⛔ | ⛔ | ✅ |
| Create contract | ⛔ | ✅ | ⛔ | ⛔ | ⛔ |
| Edit contract | ⛔ | 🔸 own, Draft only | ⛔ | ⛔ | ⛔ |
| Delete contract | ⛔ | 🔸 own, Draft only | ⛔ | ⛔ | ⛔ |
| Submit for review | ⛔ | 🔸 own, Draft only | ⛔ | ⛔ | ⛔ |
| Return for changes / forward for approval | ⛔ | ⛔ | 🔸 not own (§6.1) | ⛔ | ⛔ |
| Approve / reject | ⛔ | ⛔ | ⛔ | 🔸 §6.1 | ⛔ |
| Terminate | ⛔ | ⛔ | ⛔ | 🔸 not own | ⛔ |
| Renew (manual) | ⛔ | ⛔ | ⛔ | 🔸 not own | ⛔ |
| View contract audit history | ⛔ | 🔸 own contracts | ✅ | ✅ | ✅ |
| View global audit log | ⛔ | ⛔ | ⛔ | ⛔ | ✅ |
| Manage users and roles | ⛔ | ⛔ | ⛔ | ⛔ | 🔸 not own roles (RB-05) |
| View own notifications | ✅ | ✅ | ✅ | ✅ | ✅ |

- **RB-05** An Admin cannot change their own roles or deactivate their own account (prevents lock-out and self-escalation).
- **RB-06** At least one active Admin must exist at all times. Removing the last Admin role is rejected.
- **RB-07** Deactivated users cannot sign in. Their existing sessions and API tokens stop working within 1 minute.
- **RB-08** Admin actions (user management, role assignment, global audit log) are available **only in the web UI**, never through the REST API (API-04). This keeps the API's attack surface to contract work only.

---

## 4. Domain model

### 4.1 Contract

| Field | Type | Rules |
|---|---|---|
| `Id` | GUID | Generated |
| `OrganizationId` | GUID | Set from the signed-in user (ARCH-03) |
| `ReferenceNumber` | string | `CTR-YYYY-NNNN`, sequential per calendar year, unique, immutable (**CT-01**) |
| `Title` | string | Required, 3–200 chars, trimmed |
| `Description` | string | Optional, ≤ 5,000 chars |
| `CounterpartyName` | string | Required, 2–200 chars |
| `ContractType` | enum | `Services`, `Supply`, `NDA`, `License`, `Lease` |
| `Value` | decimal(18,2) | USD. 0.00–10,000,000.00. Must be > 0 unless type is `NDA` (**CT-02**) |
| `StartDate` | date | Required |
| `EndDate` | date | Required, after `StartDate`, term ≤ 10 years (**CT-03**) |
| `InitialEndDate` | date | Copied from `EndDate` on approval and never changed afterwards. Used for the renewal term (BR-06) |
| `RenewalType` | enum | `None`, `Manual`, `Auto` |
| `RenewalNoticeDays` | int | 0–180, default 30 |
| `Status` | enum | See §6 |
| `OwnerId` | user | The creating Author. Immutable. |
| `ReviewerId` | user | The Reviewer who forwarded it (set on forward) |
| `TerminationReason` | string | Required on termination, 10–1,000 chars |
| `CreatedAt` / `UpdatedAt` | UTC timestamp | System-set |
| `RowVersion` | concurrency token | See CT-05 |
| `IsDeleted` | bool | Soft delete |

- **CT-04** Dates are calendar dates with no time component, evaluated in UTC.
- **CT-05** Updates use optimistic concurrency. The API requires `If-Match` with the contract's ETag. A stale ETag returns **412**, and the UI shows a "this contract was changed by someone else" message.
- **CT-06** Validation failures return every failing field at once, not just the first.

### 4.2 Other entities

- **Approval:** ContractId, ApproverId, Decision (`Approved` / `Rejected`), Comment, DecidedAt.
- **ReviewComment:** ContractId, AuthorId, Kind, Text (1–2,000 chars), CreatedAt. A Reviewer's comment, required when returning a contract (LC-03). Approver comments, including the required rejection comment (LC-05), are stored on the Approval.
- **AuditEntry:** see §8.
- **Notification:** UserId, ContractId, Type, Message, CreatedAt, ReadAt.
- **User:** ASP.NET Core Identity user, plus DisplayName, IsActive, OrganizationId. Roles via Identity roles. UserName: required, 3–100 characters of letters, digits and `. _ @ -`, unique. DisplayName: required, ≤ 100 chars, trimmed. Email: required, unique, on a dotted domain (AUTH-08). Password: 12–200 characters (AUTH-04). At least one role (RB-01). As with contracts (CT-06), every failing field is reported at once.
- **Organization:** Id, Name. One seeded organization in MVP.

---

## 5. Database

### 5.1 Platform and conventions

- **DB-01** **Engine:** Azure SQL Database (serverless, free offer) in Azure. Locally, a SQL Server 2022 Linux container. Each environment has its own database; nothing is shared between environments.
- **DB-02** **Schema management:** EF Core code-first migrations, committed to the repo. The image build generates an idempotent SQL script (`dotnet ef migrations script --idempotent`) and ships it inside the image as `/app/migrations.sql`, so every digest carries the schema changes it needs, including when it's promoted or rolled back long after CI ran. The deploy pipeline applies it before the Container App moves to the new image (ARCH-04, DEP-04). The app never migrates itself at startup in Azure.
- **DB-03** **Backward-compatible migrations (expand/contract):** during a blue/green deploy (DEP-12), the old and new revisions run against the same database at the same time: the migrations run before the new revision starts, while the old one is still serving visitors. A migration must therefore never break the previous release. Dropping or renaming a column happens in a later release, once no running code uses it. The same goes for **new values** in existing data: a release that writes a value the previous release can't read (a new status, say) is split in two, first a release that can read it, then one that writes it, since the previous release may still be serving visitors, or be switched back to (DEP-06). The same rule makes prod rollback safe: rolling back replaces the image but keeps the newer schema and data (DEP-06).
- **DB-04** **Identical schema everywhere:** dev, QA and prod have the same schema, including tables only used by test hooks (`TestClock`). Only data and configuration differ (ARCH-05).
- **DB-05** **Database accounts:** a migration identity with DDL rights, used only by the pipeline, and an application identity with data rights only. In production it also has no `UPDATE`/`DELETE` on `AuditEntries` (AU-03). In dev and QA it keeps them, because the test-hook reset (§10.3) clears all data. Prod also has a **maintenance identity**, used only by the weekly demo reset (DM-03): data rights, and the only database user allowed to delete audit entries, so the reset can clear them while nothing reachable from a web request can. In Azure both are managed identities using Entra ID authentication, so there are no SQL passwords. Locally, SQL authentication uses the passwords from the example config.
- **DB-06** **Reference data in migrations:** the roles and the single MVP organization are inserted by migrations. All other data comes from test hooks (§10.3) or the demo-data job (DM-03).
- **DB-07** **Collation:** case-insensitive (`SQL_Latin1_General_CP1_CI_AS`), which gives SR-01's case-insensitive search for free.
- **DB-08** **Naming:** plural PascalCase table names, primary key `Id`, foreign keys `<Entity>Id`. ASP.NET Core Identity tables keep their default names (`AspNetUsers`, `AspNetRoles`, …).
- **DB-09** **Enums are stored as strings** (`varchar`) with a `CHECK` constraint listing the allowed values, so the database is readable in queries, audit diffs and test assertions.
- **DB-10** **Tenant and soft-delete filtering:** EF Core global query filters apply `OrganizationId` (ARCH-03) and `IsDeleted = 0` to every contract query, so individual queries can't forget them. They are two **named** filters, `Tenant` and `SoftDelete`. The tenant filter is always `OrganizationId = <the signed-in user's organization>` and **fails closed**: with no tenant (a job, seeding, an anonymous request) it matches nothing. System code that must see every organization says so, ignoring the `Tenant` filter by name, so deleted contracts stay hidden (the daily job). The filter was `no tenant OR OrganizationId = tenant` until 0.2.27; that "or" kept SQL Server from using any `OrganizationId` index, so every list request read and sorted every contract (case study 0014).
- **DB-11** **Backups and retention:** Azure SQL automated backups at the default retention. Data is kept indefinitely. Prod data is fictional and restored to its baseline every week (DM-03), so no extra backup work is needed.

### 5.2 Entity relationships

```mermaid
erDiagram
    Organizations ||--o{ AspNetUsers : has
    Organizations ||--o{ Contracts : owns
    AspNetUsers ||--o{ Contracts : "owns (OwnerId)"
    AspNetUsers |o--o{ Contracts : "reviewed (ReviewerId)"
    Contracts ||--o{ Approvals : has
    AspNetUsers ||--o{ Approvals : decides
    Contracts ||--o{ ReviewComments : has
    AspNetUsers ||--o{ ReviewComments : writes
    AspNetUsers ||--o{ Notifications : receives
    Contracts |o--o{ Notifications : about
    Organizations ||--o{ ReferenceCounters : numbers
```

`AuditEntries`, `JobRuns` and `TestClock` deliberately have **no foreign keys**, so audit history survives any later change to the rows it describes.

### 5.3 Tables

Types are SQL Server types. "NN" = `NOT NULL`. All timestamps are `datetime2(3)` in UTC.

**`Organizations`**

| Column | Type | Constraints |
|---|---|---|
| Id | uniqueidentifier | PK |
| Name | nvarchar(200) | NN, unique |
| CreatedAt | datetime2(3) | NN |

**`AspNetUsers`** (standard Identity columns, plus:)

| Column | Type | Constraints |
|---|---|---|
| OrganizationId | uniqueidentifier | NN, FK → Organizations |
| DisplayName | nvarchar(100) | NN |
| IsActive | bit | NN, default 1 (RB-07) |
| IsDemoAccount | bit | NN, default 0 (DM-02) |

Roles use the standard `AspNetRoles` / `AspNetUserRoles` tables.

**`Contracts`**

| Column | Type | Constraints |
|---|---|---|
| Id | uniqueidentifier | PK, assigned by the Domain layer (random GUID, index fragmentation is acceptable at this scale) |
| OrganizationId | uniqueidentifier | NN, FK → Organizations |
| ReferenceNumber | varchar(20) | NN, unique per `(OrganizationId, ReferenceNumber)` (CT-01) |
| Title | nvarchar(200) | NN |
| Description | nvarchar(max) | Null, `CHECK (LEN(Description) <= 5000)` |
| CounterpartyName | nvarchar(200) | NN |
| ContractType | varchar(20) | NN, CHECK in enum values |
| Value | decimal(18,2) | NN, `CHECK (Value BETWEEN 0 AND 10000000)` |
| StartDate | date | NN |
| EndDate | date | NN, `CHECK (EndDate > StartDate)` |
| InitialEndDate | date | Null until approval (BR-06) |
| RenewalType | varchar(10) | NN, CHECK in enum values |
| RenewalNoticeDays | smallint | NN, default 30, `CHECK (RenewalNoticeDays BETWEEN 0 AND 180)` |
| Status | varchar(20) | NN, CHECK in enum values |
| ApprovalRound | int | NN, default 0. Incremented each time the contract enters `PendingApproval` |
| OwnerId | nvarchar(450) | NN, FK → AspNetUsers |
| ReviewerId | nvarchar(450) | Null, FK → AspNetUsers |
| TerminationReason | nvarchar(1000) | Null |
| TerminatedAt | datetime2(3) | Null |
| ExpiringNotifiedAt | datetime2(3) | Null. Set when the BR-09 notification goes out, to prevent duplicates |
| IsDeleted | bit | NN, default 0 |
| DeletedAt | datetime2(3) | Null |
| CreatedAt / UpdatedAt | datetime2(3) | NN |
| RowVersion | rowversion | Concurrency token (CT-05); the API's ETag is derived from it |

Indexes:
- `(OrganizationId, Status, EndDate)` for the daily job and the expiring-soon filter
- `(OrganizationId, UpdatedAt DESC)` for the default list sort
- `(OrganizationId, CounterpartyName)` for the counterparty filter
- `(OrganizationId, EndDate)` and `(OrganizationId, Value)` for sorting by end date or value, and value ranges (added 0.2.27, case study 0014)

The database `CHECK` constraints duplicate the application's validation on purpose. If a bug lets bad data past the app, the database still rejects it. The app's validation is tested at every layer; the constraints themselves aren't tested, since only a test that bypasses the app could reach them ([ADR 0022](adr/0022-no-integration-test-layer.md)).

**`Approvals`**

| Column | Type | Constraints |
|---|---|---|
| Id | uniqueidentifier | PK |
| ContractId | uniqueidentifier | NN, FK → Contracts |
| ApprovalRound | int | NN. Copied from the contract when the decision is made |
| ApproverId | nvarchar(450) | NN, FK → AspNetUsers |
| Decision | varchar(10) | NN, `Approved` or `Rejected` |
| Comment | nvarchar(2000) | Null. Required by the app for rejections |
| DecidedAt | datetime2(3) | NN |

- Unique `(ContractId, ApprovalRound, ApproverId)`: the database itself prevents one person approving the same round twice (BR-04).
- "Clearing" approvals on rejection (LC-05) means starting a new round. Old rows stay for history and are never deleted.

**`ReviewComments`**

| Column | Type | Constraints |
|---|---|---|
| Id | uniqueidentifier | PK |
| ContractId | uniqueidentifier | NN, FK → Contracts |
| AuthorId | nvarchar(450) | NN, FK → AspNetUsers |
| Kind | varchar(20) | NN, `Return` or `Forward` |
| Text | nvarchar(2000) | NN |
| CreatedAt | datetime2(3) | NN |

**`Notifications`**

| Column | Type | Constraints |
|---|---|---|
| Id | uniqueidentifier | PK |
| UserId | nvarchar(450) | NN, FK → AspNetUsers |
| ContractId | uniqueidentifier | Null, FK → Contracts |
| Type | varchar(30) | NN |
| Message | nvarchar(500) | NN |
| CreatedAt | datetime2(3) | NN |
| ReadAt | datetime2(3) | Null |

Index `(UserId, ReadAt)` for the unread count.

**`AuditEntries`**

| Column | Type | Constraints |
|---|---|---|
| Id | bigint | PK, identity (preserves insertion order) |
| OrganizationId | uniqueidentifier | NN |
| Timestamp | datetime2(3) | NN |
| ActorUserId | nvarchar(450) | Null (null = system) |
| ActorDisplayName | nvarchar(100) | NN (copied, so history reads correctly after renames) |
| Action | varchar(50) | NN |
| EntityType | varchar(50) | NN |
| EntityId | varchar(50) | NN |
| Changes | nvarchar(max) | Null, `CHECK (ISJSON(Changes) = 1)` |
| CorrelationId | varchar(64) | NN |

Indexes: `(EntityType, EntityId, Timestamp)` for contract history, `(OrganizationId, Timestamp DESC)` for the global log.

**`ReferenceCounters`** (CT-01)

| Column | Type | Constraints |
|---|---|---|
| OrganizationId | uniqueidentifier | PK part 1 |
| Year | smallint | PK part 2 |
| LastNumber | int | NN |

The next number is taken inside the contract-creation transaction with an `UPDLOCK, HOLDLOCK` read, so concurrent creates never get the same number. The load tests check this (LT-02, §2). Numbers are zero-padded to 4 digits and simply grow longer after 9999.

**`JobRuns`** (JOB-02, JOB-04)

| Column | Type | Constraints |
|---|---|---|
| Id | bigint | PK, identity |
| JobName | varchar(50) | NN |
| RunDate | date | NN. The business date processed, from `IClock` |
| StartedAt / CompletedAt | datetime2(3) | NN / Null |
| Status | varchar(20) | NN, `Running`, `Succeeded` or `Failed` |
| ItemsChanged | int | Null |
| Error | nvarchar(max) | Null |

Filtered unique index on `(JobName, RunDate) WHERE Status = 'Succeeded'`, so a date can only succeed once (JOB-02).

**`DataProtectionKeys`**

ASP.NET Core's shared key ring (the standard EF Core data-protection table), so sign-in cookies survive restarts and work across replicas.

**`TestClock`** (TH-04)

| Column | Type | Constraints |
|---|---|---|
| Id | int | PK, `CHECK (Id = 1)` (single row) |
| OffsetSeconds | bigint | NN, default 0 |
| UpdatedAt | datetime2(3) | NN |

Present in every environment (DB-04), but only read when test hooks are enabled (TH-01). In prod, `IClock` is the real clock and ignores this table.

---

## 6. Contract lifecycle

```mermaid
stateDiagram-v2
    [*] --> Draft : create (Author)
    Draft --> Deleted : delete (owner)
    Draft --> InReview : submit (owner)
    InReview --> Draft : return for changes (Reviewer)
    InReview --> PendingApproval : forward (Reviewer)
    PendingApproval --> Draft : reject (Approver)
    PendingApproval --> Approved : required approvals met
    Approved --> Active : start date reached (system)
    Approved --> Terminated : cancel before start (Approver)
    Active --> Active : renew (Approver / system auto-renew)
    Active --> Expired : end date passed, no renewal (system)
    Active --> Terminated : terminate (Approver)
    Expired --> [*]
    Terminated --> [*]
    Deleted --> [*]
    note right of Deleted
        Soft delete (IsDeleted = 1), not a Status value.
        The row and its reference number are kept.
    end note
```

| ID | Transition | Actor | Preconditions | Effects |
|---|---|---|---|---|
| **LC-01** | create → Draft | Author | Valid fields | Reference number assigned |
| **LC-02** | Draft → InReview | Owner | All fields valid; `StartDate` ≥ today | Notifies all Reviewers |
| **LC-03** | InReview → Draft | Reviewer (not owner) | Comment required | Notifies owner |
| **LC-04** | InReview → PendingApproval | Reviewer (not owner) | — | `ReviewerId` set; notifies Approvers |
| **LC-05** | PendingApproval → Draft | Approver | Comment required; SoD rules | **All** existing approvals cleared; notifies owner |
| **LC-06** | PendingApproval → Approved | System, on final approval | Required approval count met (BR-03) | Notifies owner |
| **LC-07** | Approved → Active | System (daily job) or immediately on approval | `StartDate` ≤ today | — |
| **LC-08** | Approved → Terminated | Approver (not owner) | Reason required | Notifies owner |
| **LC-09** | Active → Terminated | Approver (not owner) | Reason required | Notifies owner |
| **LC-10** | Active → Expired | System (daily job) | `EndDate` < today and not auto-renewed | Notifies owner |
| **LC-11** | Active → Active (renew) | Approver (manual) or system (auto) | See BR-06/BR-07 | `EndDate` extended |
| **LC-12** | Draft → deleted | Owner | — | Soft delete; reference number is not reused |

- **LC-13** Any transition not listed above is rejected with **409 Conflict** and leaves the contract unchanged. This includes transitions out of the terminal states `Expired` and `Terminated`.
- **LC-14** Each transition is atomic. The state change, approval/comment records, audit entry and notifications commit together or not at all.
- **LC-15** Contracts can only be edited in `Draft`. Editing anything after submission requires returning the contract to Draft first.

### 6.1 Separation of duties and approval rules

- **BR-01** A contract's owner can never review, approve, reject, terminate or renew that contract, whatever roles they hold.
- **BR-02** The Reviewer who forwarded a contract cannot also approve it.
- **BR-03** Approvals required: **1** if `Value` < $50,000.00, **2** if `Value` ≥ $50,000.00 (boundary: exactly $50,000.00 needs 2).
- **BR-04** When two approvals are required, they must come from two different users. An Approver cannot approve the same contract twice.
- **BR-05** A single rejection at any point sends the contract back to Draft (LC-05), even if one approval was already recorded.

### 6.2 Dates, renewals and expiry

- **BR-06** **Auto-renew:** if `RenewalType = Auto`, on the day after `EndDate` the system extends `EndDate` by the original term length (`InitialEndDate − StartDate`, so the term doesn't grow with each renewal) instead of expiring the contract. If the extension would push the total term past 10 years from `StartDate`, the contract expires instead. Recorded in the audit trail with the system as actor.
- **BR-07** **Manual renew:** if `RenewalType = Manual`, an Approver may renew an `Active` contract while it is "expiring soon" (BR-08). The new `EndDate` must be after the current one, and the total term must stay ≤ 10 years from the original `StartDate`.
- **BR-08** **Expiring soon:** an `Active` contract is "expiring soon" when `today ≥ EndDate − RenewalNoticeDays`. This is a derived flag, not a state.
- **BR-09** When a contract first becomes expiring soon, the owner and all Approvers get one notification. No duplicates on later days.
- **BR-10** Contracts with `RenewalType = None` expire normally. Renew is not available for them.
- **BR-11** A contract whose `EndDate` is already in the past cannot be forwarded or approved (**409**). It must be returned to Draft and its dates corrected.

### 6.3 Scheduled job

- **JOB-01** One daily job (06:00 UTC in prod, JOB-03) runs in order: activate (LC-07) → auto-renew (BR-06) → expire (LC-10) → expiring-soon notifications (BR-09).
- **JOB-02** The job is idempotent: running it twice for the same date changes nothing the second time.
- **JOB-03** The job logic is a service in Application/Infrastructure, invoked by an **Azure Container Apps scheduled Job** in Azure. Not an in-process timer, since the web app scales to zero. The scheduled Job runs the app's own image in job mode, `ContractDemo.Web --job daily`, which runs the job once and exits: 0 on success, 1 if the job failed, 2 if it can't run (an unknown job name, or `demo-reset` without DM-01's demo mode) ([ADR 0021](adr/0021-scheduled-jobs-run-the-app-image.md)). The deploy moves it to each new image with the app (DEP-04). Only prod has scheduled Jobs: dev and QA run the job through the test hook (§10.3), when their tests need it, so a schedule there would change data under a running test.
- **JOB-04** Each run logs what it changed and records audit entries with the system as actor.

---

## 7. Search and listing

- **SR-01** The contract list supports filters: status (multi-select), contract type, counterparty (contains, case-insensitive), value range, start/end date ranges, owner (deactivated owners included, so past contracts stay findable for audits), expiring soon, and in the web UI "Needs my action" (UI-05). A range whose start is after its end is rejected. In the web UI, statuses are added one at a time from a dropdown with a + button, and the selected ones are listed beside it, each with × to remove it, so it's always visible which are selected and no modifier keys are needed.
- **SR-02** Free-text search `q` matches reference number (exact or prefix) and title/counterparty (contains).
- **SR-03** Sort by reference number, title, counterparty, value, start date, end date, status. Default sort is `UpdatedAt` descending.
- **SR-04** Pagination: `page` (≥ 1, default 1) and `pageSize` (1–100, default 20). Out-of-range values return **400**. Responses include `totalCount`, `page`, `pageSize`, `totalPages`.
- **SR-05** Results respect visibility rules (RB-04). Drafts never appear in other users' results.

---

## 8. Audit trail

- **AU-01** The following are audited: contract create, update (with field-level before/after values), delete, every lifecycle transition, approvals and rejections, renewals, user create/update/deactivate, role changes, sign-in success and failure on an account, account lockout. A sign-in whose user name matches no account isn't about anyone, so it goes to the application logs instead (without the typed user name, per AU-04).
- **AU-02** Audit entry fields: Id, Timestamp (UTC, from `IClock`), ActorUserId (null for system), ActorDisplayName, Action, EntityType, EntityId, Changes (JSON before/after), CorrelationId (the request's trace ID). Changes names statuses, contract types and other enumerated values (`"from":"Draft"`), never their numbers, so entries stay readable and stay right if the list of values ever changes order.
- **AU-03** The audit log is append-only. No API or UI updates or deletes entries, and in production the application's database user has no `UPDATE`/`DELETE` permission on the audit table (DB-05). The one exception is prod's weekly demo reset (DM-03), which clears all data, audit history included, as a separate maintenance identity: the demo's past visitors' actions aren't history worth keeping.
- **AU-04** Audit entries never contain passwords, password hashes or tokens. A sign-in entry never records the text typed as the user name, since that may be a password typed in the wrong box: it records the matched account's own user name.

---

## 9. Interfaces

### 9.1 Authentication

- **AUTH-01** Users are created by Admins. There is no self-registration.
- **AUTH-02** Web UI uses cookie authentication with an anti-forgery token on every form. The sign-in and anti-forgery cookies are `HttpOnly`, and `Secure` whenever the request came over HTTPS (in every deployed environment, behind the platform's HTTPS proxy), so a browser never sends them over plain HTTP. The ZAP scan checks this (SEC-01).
- **AUTH-03** API uses JWT bearer tokens from `POST /api/v1/auth/token` (username + password), valid for 60 minutes.
- **AUTH-04** Password policy: minimum 12 characters, can't contain the username.
- **AUTH-05** Lockout (per account): 5 consecutive failed sign-ins lock the account for 15 minutes. Demo accounts (DM-01) are exempt: their passwords are public, so lockout protects nothing and would let any visitor lock every other visitor out.
- **AUTH-06** Rate limit (per client IP): sign-in endpoints accept 60 requests per minute per client IP by default, configurable per environment (`RateLimits__SignInPerMinute`). Excess requests return **429**. It slows one source trying many accounts; several people on one network still fit under it.
- **AUTH-07** Sign-in failure messages are identical for "unknown user", "wrong password" and "locked out", so they don't reveal which accounts exist.
- **AUTH-08** A user's email address must be on a dotted domain (`name@example.com`). Users are people, and a dotless domain (`localhost`, `intranet`) names a single machine or a local network.

### 9.2 REST API (`/api/v1`)

Documented by an OpenAPI 3 description served at `/swagger` (dev/QA) and committed to the repo as [`docs/openapi.json`](openapi.json); CI fails any image whose API differs from it (CI-12), so the file always describes each release. The Playwright suite checks the Swagger UI page wherever it runs: it renders with no content security policy violations or script errors (its policy is the one exception in OPS-07), it lists exactly the operations in this table plus `/version` and none of the test hooks, and "Try it out" can send a request.

| Method | Path | Notes |
|---|---|---|
| POST | `/auth/token` | Get JWT |
| GET | `/contracts` | List/search (§7) |
| POST | `/contracts` | Create (LC-01) |
| GET | `/contracts/{id}` | Returns `ETag` header |
| PUT | `/contracts/{id}` | Requires `If-Match` (CT-05) |
| DELETE | `/contracts/{id}` | LC-12 |
| POST | `/contracts/{id}/submit` | LC-02 |
| POST | `/contracts/{id}/return` | LC-03, body: comment |
| POST | `/contracts/{id}/forward` | LC-04 |
| POST | `/contracts/{id}/approve` | Body: optional comment |
| POST | `/contracts/{id}/reject` | LC-05, body: comment |
| POST | `/contracts/{id}/terminate` | Body: reason |
| POST | `/contracts/{id}/renew` | Body: new end date (BR-07) |
| GET | `/contracts/{id}/audit` | Contract history |
| GET | `/notifications` | Current user's |
| POST | `/notifications/{id}/read` | Mark as read |

**Status code conventions (API-01):**

| Code | Meaning |
|---|---|
| 200 / 201 / 204 | Success (201 with `Location` header on create) |
| 400 | Validation failure (field-level errors) |
| 401 | Not authenticated |
| 403 | Authenticated, the resource is visible, but the action isn't allowed for this user |
| 404 | Not found, or not visible to this user (RB-04) |
| 409 | Business rule or invalid state transition |
| 412 | Stale `If-Match` (CT-05) |
| 428 | `If-Match` missing on `PUT` (CT-05) |
| 429 | Rate limited |

- **API-02** All errors use RFC 9457 Problem Details (`application/problem+json`), with a stable machine-readable `code` (e.g. `contract.invalid_transition`, `contract.separation_of_duties`) and the request `traceId`. This includes errors the framework produces itself: a missing or invalid bearer token is `auth.unauthenticated`, an unknown API path `resource.not_found`, a body that isn't JSON `request.unsupported_media_type`. No error body includes a stack trace or database error.
- **API-03** All timestamps are ISO 8601 UTC. All money values are JSON numbers with 2 decimal places.
- **API-04** The API exposes **no Admin functionality**: user management, role assignment and the global audit log exist only in the web UI (RB-08). Requests to paths such as `/api/v1/users` or `/api/v1/audit` return **404**, and a test asserts this.

### 9.3 Web UI (MVC)

| Screen | Who | Notes |
|---|---|---|
| Sign in | Everyone | Shows demo accounts in prod (§10.4) |
| Dashboard | All | A count of contracts waiting on me; my drafts, awaiting my review/approval, expiring soon, each with its total and a "View all" link (UI-05); links to all contracts and to past (expired and terminated) contracts; recent activity |
| Contract list | All | Filters, sort, pagination (§7) |
| Contract detail | All with visibility | Fields, state, approvals, comments, history tab. Action buttons only for allowed actions |
| Create / edit contract | Author | Server-side validation messages per field |
| User management | Admin | List, create, deactivate, assign roles |
| Audit log | Admin | Filterable, paginated |
| Notifications | All | Unread count in the header |

- **UI-01** Every interactive element and key data cell has a stable `data-testid` attribute. Test selectors never depend on CSS classes or layout.
- **UI-02** Meets **WCAG 2.2 AA**: labelled form controls, keyboard operable, visible focus, sufficient contrast, errors announced to screen readers. A field whose value was refused is marked invalid (`aria-invalid`) and described by its error message (`aria-describedby`), so the error is read with the field; and a page showing refused input has a title starting "Error: ", the first thing a screen reader reads when the page loads.
- **UI-03** Responsive down to 375 px width.
- **UI-04** Every page shows a footer with environment name and version (e.g. `QA · 1.4.0 · a1b2c3d`), except that prod shows the version only.
- **UI-05** **Waiting on me.** A contract waits on a user when they can act on it now: their own drafts (Author); contracts in review that they don't own (Reviewer, BR-01); contracts pending approval that they don't own, didn't forward, and haven't decided this round (Approver, BR-01, BR-02, BR-04). The dashboard shows the total across the user's roles, and each list shows its first 5 with its total and a "View all" link to the contract list filtered to that list (the "Needs my action" filter). A list never hides work silently: when it shows fewer than its total, it says so.
- **UI-06** Every date is shown and entered as `YYYY-MM-DD` (ISO 8601). Date inputs are text fields with that pattern and placeholder, not the browser's native date picker, whose format follows the browser's locale.
- **UI-07** After a lifecycle action, the user goes back to the contract's page. If the action took the contract out of their sight (a Reviewer returning it, or an Approver rejecting it, makes it a Draft that only its owner can see, RB-04), they go to their dashboard instead, with a message naming the contract and saying why it's no longer visible, never to a "Not Found" page.
- **UI-08** **Title Case for short interface text**, following SAP Fiori's UI text guidelines: page titles, headings, table column headers, field labels, buttons, links, navigation, checkbox labels, drop-down options and status names are in Title Case ("User Name", "New Contract", "Owned by Me", "Pending Approval"). Articles, short conjunctions and prepositions stay lowercase unless they come first or last, or are part of a verb ("Sign In"). Sentences use sentence case: messages, help text, placeholders and notifications ("You have no drafts.").

---

## 10. Environments and operations

### 10.1 Environments

| | Dev | QA | Prod |
|---|---|---|---|
| Deploy trigger | Automatic when CI passes on `main` | Manual promotion from dev (§10.6) | Manual promotion from QA, only if QA's tests passed (§10.6) |
| Image | Built once, only when the app changes (CI-07) | The digest dev is running | The digest QA is running |
| Test hooks (§10.3) | Enabled | Enabled | **Absent** |
| Data | Seed data, freely reset | Reset before each test run | Demo data (§10.4) |
| Swagger UI | On | On | Off |
| Scale | To zero | To zero | 1 warm replica (the database still auto-pauses) |
| ASP.NET profile | `Staging` | `Staging` | `Production` |

`ASPNETCORE_ENVIRONMENT` is a behaviour profile, not the environment's name (that is `dev`, `qa` or `prod`, which `/version` reports). `Development` is for a developer's own machine only: it turns off HSTS (a browser would cache it for every site on `localhost`) and shows the developer exception page with stack traces, so no deployed environment may use it (OPS-07); Terraform rejects it. `Staging` means deployed but not prod. `Production` differs from it only in that test hooks and Swagger can't register.

### 10.2 Operational endpoints

- **OPS-01** `GET /health/live`: process is up. No dependencies checked.
- **OPS-02** `GET /health/ready`: database reachable and migrations current. Returns 503 otherwise.
- **OPS-03** `GET /version`: `{ version, commitSha, environment, revision, buildTime, ciRunNumber }`. `version`, `commitSha`, `buildTime` and `ciRunNumber` (the CI run that built the image, null for local builds) are baked into the image at build; `revision` is the Container Apps revision serving the request (null outside Azure). It doesn't report the image digest: an image can't contain its own digest, so the app could only repeat a value it was given. The pipeline reads the digest from Azure instead (DEP-04).
- **OPS-04** **Metrics** ([ADR 0023](adr/0023-push-metrics-to-grafana-cloud.md)): the app pushes its metrics to Grafana Cloud's OTLP endpoint once a minute with OpenTelemetry, in each environment whose Terraform sets `metrics` (endpoint and instance id; the token is `grafana-metrics-token` in its Key Vault). With no endpoint nothing is sent, and the app refuses to start with an endpoint but no token. There is no `/metrics` page. Every metric is counted in memory and none queries the database, so sending never wakes it. Labels have small fixed sets of values: route patterns, never addresses; seeded demo account names, never what was typed. Sent:
  - HTTP requests (rate, duration, status by route) and .NET runtime metrics (memory, garbage collection, thread pool)
  - `contractdemo.contract.actions`: every contract action, by its audit action (created, submitted, approved, rejected, expired…)
  - `contractdemo.sign_ins`: sign-in attempts by `outcome` (succeeded, failed, locked_out), `account` (a seeded demo account's name, `other` for accounts an Admin created, `unknown` for a name matching no account) and `channel` (`web` or `api`)
  - `contractdemo.visitors.today`: unique visitors so far today (UTC), all (`signed_in="any"`) and signed in (`"yes"`). A visitor is a client IP address (an IPv6 address's first 64 bits) that fetched a web page: a GET answered 200 with HTML, from a user agent starting `Mozilla/` that doesn't look like a robot or a headless browser. **No IP address is kept:** each is turned into an HMAC-SHA256 fingerprint with a random key that exists only in memory and is replaced at midnight UTC, along with that day's fingerprints, so only the two counts leave the app. At most 100,000 fingerprints a day are kept. The counts are approximate (people share and change addresses), restart with the app, and assume one copy is running, as in prod.

  Not yet covered: contracts by status (needs counting without a database query) and the scheduled jobs' duration and items changed (they run as short-lived containers).
- **OPS-05** Structured JSON logs with trace ID. Logs never contain passwords, tokens or full request bodies.
- **OPS-06** Startup retries the database connection with backoff for up to 90 seconds (the Azure SQL free tier may be resuming from auto-pause). Until then `/health/ready` returns 503.
- **OPS-07** Security headers on all responses: HSTS, CSP, `X-Content-Type-Options`, `Referrer-Policy`, frame-ancestors denied. HSTS is sent in every deployed environment, never on a developer's machine (§10.1).
- **OPS-08** **Budget:** prod's resource group has a monthly Azure cost budget ($30). The subscription's Owners are emailed at 50%, 80% and 100% of actual spending, and when the month is forecast to exceed it.
- **OPS-09** **Alerts** ([ADR 0024](adr/0024-alerts-and-uptime-check-in-grafana.md)): Grafana Cloud probes prod's `/health/live` from two locations outside Azure every 2 minutes, and emails the owner when prod is down (most probes failing for 4 minutes), silent (no metrics for 10 minutes), answers with any 5xx, is slow (p95 over 2 s for 10 minutes with at least 20 requests in each 10), or sees over 10 failed sign-ins on unknown names in 15 minutes; and again when each resolves. The checks never touch the database. The alerts, check and dashboard are managed by Terraform (`infra/monitoring/`).
- **OPS-10** **Weekly report:** every Monday from 04:45 UTC, the quarter hour before the demo reset (DM-03), Grafana Cloud emails the owner prod's week: unique visitors (each UTC day's count from OPS-04, added up, and the busiest day), how many of them signed in, sign-ins succeeded and failed, and contracts created and contract actions in all. It's an alert rule whose trigger is true only in that quarter hour, sent through its own contact point with no "resolved" email. Managed by Terraform with the alerts (`infra/monitoring/`). The numbers are approximate (OPS-04: one visitor per address per day, and a restart loses that day's count so far).

### 10.3 Test hooks (dev and QA only)

| Method | Path | Purpose |
|---|---|---|
| POST | `/api/test/reset` | Delete all data and re-seed the baseline dataset |
| POST | `/api/test/seed` | Load a named scenario (e.g. `expiring-contracts`, `large-dataset`) |
| GET/PUT | `/api/test/clock` | Read, set or advance the application clock. `PUT` body: exactly one of `{"utcNow": "<ISO 8601>"}`, `{"advanceDays": n}` or `{"advanceSeconds": n}` |
| DELETE | `/api/test/clock` | Return to real time |
| POST | `/api/test/jobs/daily` | Run the daily job immediately (JOB-01) |

- **TH-01** Test hooks are registered only when **both** the environment is not `Production` **and** `TestHooks__Enabled=true`. In prod the routes do not exist and return **404**.
- **TH-02** A prod smoke test asserts every test-hook route returns 404.
- **TH-03** Test hooks require a separate API key (`X-Test-Key`) as well, so a misconfigured environment still isn't open to anyone.
- **TH-04** The adjustable clock stores its offset in the database, so all replicas agree on "now".

### 10.4 Production demo mode

- **DM-01** Prod contains realistic, entirely fictional demo data, plus one demo account per role. The sign-in page lists one active seeded account per role combination (Viewer, Author, Reviewer, Approver, Admin, Author + Approver) and the shared seed password, which is public by design. The password stands alone on its line, with nothing around it to copy by mistake, next to a Copy button (shown only where the browser can copy). Only an environment with demo mode on (`Demo:Enabled`, prod only) shows them; dev and QA keep their seed password private, and an environment can't have demo mode and test hooks both on (Terraform refuses the plan). Demo accounts keep their roles' full permissions, so visitors can try every workflow; the weekly reset (DM-03) undoes whatever they change.
- **DM-02** Demo accounts cannot change their password or roles. Every seeded account (SD-01) is a demo account, since they all share the seed password.
- **DM-03** A weekly scheduled job (Mondays 05:00 UTC, an hour before that day's JOB-01 run) restores prod demo data to its baseline, so visitors can't leave it broken for long. This is part of the product, not a test hook: it's the app's job mode, `--job demo-reset` (JOB-03), which refuses to run unless demo mode is on, so it can never wipe an environment that isn't the demo site. It clears all data, audit history included, signed in as the maintenance identity (DB-05). It can also be started by hand (`az containerapp job start`). Weekly rather than nightly: visitors' changes stay visible for a few days, and dev and QA need no scheduled reset, since their tests reset data on every run.
- **DM-04** In the hour before the weekly reset (DM-03), every page of the demo site shows a banner above the navigation: when the reset happens (in the visitor's own time and in UTC), how many minutes are left, and that anything added or changed before then will be removed. The minutes count down while the page stays open. The reset time is a setting (`Demo:ResetDay`, `Demo:ResetHourUtc`, `Demo:ResetWarningMinutes`) whose defaults match the reset job's schedule in Terraform; a unit test fails if they differ. Only with demo mode on, so dev and QA never show it.

### 10.5 Continuous integration

Defined in `.github/workflows/ci.yml`. It runs on every pull request to `main` and every push to `main`, on GitHub-hosted runners.

- **CI-01** **Build and unit test:**
  - `dotnet format` must report no changes
  - the Release build must have no warnings (warnings are errors)
  - EF Core must report no model changes without a migration
  - all unit tests pass
  - TRX, JUnit and Cobertura coverage files are kept as artifacts
  - unit-test coverage meets its floors (CI-11)
  - the test-report scrubber passes its tests (DEP-14)
- **CI-02** **Image smoke check:** the built image is started as Production with no database. `/health/live` must be 200, `/health/ready` 503, `/version` must report the commit and version being built, and every test-hook route must be 404 (TH-02).
- **CI-03** **Image scan:** Trivy fails the build on any high or critical vulnerability (NFR-03). The full report is kept as an artifact.
- **CI-04** **Publish:** on `main` only (pushes and manual runs, never pull requests), the image is pushed to GHCR tagged with the full commit SHA, its content key (`content-<key>`, CI-07) and its version (`<version>`, DEP-09), and the commit is tagged `v<version>`, with an SBOM and provenance attestation. The job outputs the image digest for the dev deployment (§10.6).
- **CI-05** **Static analysis:** CodeQL analyses the C# source on every PR and push. Code scanning is free only for public repositories, so the job is skipped whenever the repo is private (it was until 2026-12-20).
- **CI-06** **Dependencies:** actions are pinned to commit SHAs and base images by digest. Dependabot proposes weekly updates for NuGet packages, base images and actions ([ADR 0015](adr/0015-pin-ci-dependencies.md)).
- **CI-07** **Images only for image changes:** CI-01 runs on every change. The image (CI-02 to CI-04), and with it a dev deploy, is built only when the change touches an **image input**: `src/`, the `Dockerfile`, `.dockerignore`, `global.json`, `Directory.Build.props`, `Directory.Packages.props`, `.editorconfig` or `dotnet-tools.json` (listed in `scripts/ci/image-inputs.sh`, kept in step with the Dockerfile's `COPY` lines). Changes to docs, tests, workflows or infrastructure alone build no image. The decision is **content-addressed** ([ADR 0020](adr/0020-content-addressed-images.md)): the **content key** is a SHA-256 of `git ls-tree` over the image inputs, and CI builds only when GHCR has no `content-<key>` image. Pushes, pull requests and manual runs follow the same rule, so an app change whose run failed, was rejected or was cancelled is built by the next run of any kind. When the lookup can't answer (registry or auth trouble), CI builds. A manual run with `force` rebuilds and republishes even when the image exists. Changes to `ci.yml` itself aren't image inputs, so rebuilding with new CI settings takes a forced run. `scripts/ci/test-image-changes.sh` tests this rule and the dev deploy's (DEP-01).
- **CI-08** **Version:** `0.2.<N>`, where N is the number of commits in `main`'s first-parent history that changed an image input. It goes up exactly when the app changes, and is reproducible from git alone. (Before 2026-12-13 the version was `0.1.<CI run number>`, up to 0.1.21; the new minor keeps versions increasing.) Rebuilding the same commit gives the same version and a new digest; `/version`'s `ciRunNumber` tells the two builds apart (OPS-03).

- **CI-09** **Terraform checks:** on every change, `terraform fmt -check` must report no changes under `infra/`, and every root module (`bootstrap`, `envs/dev`, `envs/qa`, `envs/prod`) must pass `terraform validate`. Init runs with no backend and with the lock files read-only, so the job needs no Azure credentials and fails if a lock file is out of date. The envs use the shared module, so validating them checks it too. Plans and applies stay manual ([ADR 0003](adr/0003-use-terraform.md)).
- **CI-10** **Secret scan:** on every change, gitleaks (pinned by version and checksum, ADR 0015) scans every commit in the repository's history, so a secret that was committed and later deleted is still found. `.gitleaks.toml` uses the default rules plus an allowlist of exact values that are public on purpose (the local test hooks key, the CI smoke check's placeholders, and the name of the Key Vault secret that held the GHCR pull token, which older commits still contain); anything else fails the build. Findings are logged with their values redacted.
- **CI-11** **Coverage floors** (NFR-07): after the unit tests, `scripts/ci/coverage.py` reads their Cobertura report, writes line and branch coverage for every assembly to the job summary, and fails the build if an assembly with a floor is below it or missing from the report. Floors are set for **Domain** (95% lines, 88% branches) and **Application** (80% lines, 72% branches), a few points under the levels measured on 2026-12-19 (Domain 97.0% / 91.4%, Application 82.8% / 75.5%), so a real drop fails without every small change having to add tests. Web and Infrastructure have no floor: they're mostly wiring and data access, covered by the API and UI suites, which this report doesn't measure. Coverage shows which code the unit tests ran, not whether they checked it, so the floors catch untested code creeping in and don't replace reviewing the tests. Floors are raised when coverage rises, and never lowered to get a change through.
- **CI-12** **API description:** after the smoke check (CI-02), the built image is started as Staging with no database, and the OpenAPI description it serves (without its `servers` entry, which only echoes the request's address) must equal the committed `docs/openapi.json` (§6), or the build fails. So every published image, and so every release, has its API description in the repo. `scripts/ci/check-openapi.sh <image> --write` updates the file after an API change. The file isn't an image input (CI-07), so a change to it alone is checked by the next image build.

There is no integration-test job: the layer isn't built ([ADR 0022](adr/0022-no-integration-test-layer.md), §2).

### 10.6 Deployment, promotion and rollback

Separate workflows for dev, QA and prod (DEP-01), all built on one reusable deploy workflow ([ADR 0016](adr/0016-separate-promotion-workflows.md)). The image is never rebuilt after CI; environments receive the same digest ([ADR 0004](adr/0004-promote-one-image-digest.md)).

- **DEP-01** **Workflows:**
  - `deploy-dev.yml` runs automatically when CI succeeds on `main` (a push or a manual run), and deploys the digest CI published (CI-04). When CI published no image (CI-07) but the commit changed an image input, its content already had an image (a revert), so it deploys that image, found by its content tag. When the commit changed no image input, it deploys nothing and dev keeps its current build, including a rollback. A reused image reports the commit and version it was built with, not the revert's.
  - `promote-qa.yml` is started manually and deploys the digest **dev is running**, then starts `test-environment.yml` against QA (DEP-10).
  - `promote-prod.yml` is started manually and deploys the digest **QA is running**, switching visitors to it automatically once it passes its checks (DEP-12).
  - `stage-prod.yml` is started manually and deploys the same digest, through the same gate and approval, but leaves visitors where they are, so a person can try it first (DEP-12).
  - `finish-prod-staging.yml` is started manually, and approved like any prod deploy: it switches visitors to the staged version, switches back to the previous one (DEP-06), or discards the staged one.
  - `prod-gate.yml` is the gate (DEP-02, DEP-03, DEP-06) that `promote-prod.yml` and `stage-prod.yml` share.

  A release from a push to prod: CI and the dev deploy run on their own, a person starts the QA promotion, QA's tests run on their own, and a person starts the prod promotion once they pass, which a reviewer approves before it deploys (DEP-11). The manual steps are the release decisions.
- **DEP-02** **What gets promoted:** the promotion workflow reads the digest from the source environment's deployment record (DEP-08), which is written only after that deploy passed verification. It then checks that the source's `/version` still reports the record's commit, and refuses to promote if not, so a stale record can't promote the wrong build. This needs no Azure sign-in, so promoting to QA never signs in as dev's deploy identity. A digest can also be passed explicitly (to deploy from a known build, or to roll back). Images are only ever deployed by `sha256` digest, never by tag.
- **DEP-03** **Prod gate:** by default, `promote-prod.yml` and `stage-prod.yml` (through `prod-gate.yml`) refuse a digest unless QA's test suites (Bruno, Playwright and the ZAP baseline scan, SEC-01) passed against that same digest. The suites run in `test-environment.yml` (DEP-10), whose runs are named `Tests on <env>: <digest>`; the latest finished run for the digest, started from `main`, decides. Cancelled and skipped runs are ignored, since they tested nothing; any other result than a pass (a failure, a timeout) blocks, and so does having no run. The load tests (LT-01, LT-02, §2) aren't part of the gate: they run on their own schedule and only report. Runs from other branches don't count, so an edited copy of the test workflow can't vouch for a build. The tests inform the release decision; they don't replace it. A person can override the gate, for example to ship an urgent security or database fix while a known minor bug is still failing:
  - the override is an explicit workflow input (`override_test_gate`), never a default
  - a written reason is required; the workflow fails without one
  - the test results for that digest (failed, or never run) are still shown in the job summary, next to the reason and who overrode
  - the deployment record (DEP-05, DEP-08) marks the deployment as overridden, with who overrode it and why, so overrides stay visible in prod's history

  Rollback (DEP-06) doesn't need the override: its digest has already run in prod.
- **DEP-04** **Deploy steps**, the same for every environment:
  1. sign in to Azure with OIDC (no stored Azure credentials)
  2. apply the image's migration script with the deploy identity, which is also the migration identity (DB-02, DB-05). The migration tool signs in with that identity's Azure CLI login only, never an implicit credential chain, because a hosted runner may run in any cloud ([case study 0003](case-studies/0003-deploy-failed-on-aws-hosted-runner.md)). GitHub's runners are outside the app's network, so the job opens a SQL firewall rule for the runner's IP and always removes it afterwards
  3. start the digest as a new revision, with no traffic (blue/green, DEP-12), always named after the workflow run (`<app>--run-<run id>-<attempt>`). Redeploying the image already on the app would otherwise reuse its revision, and a revision that failed to start stays failed, so a retry could never succeed ([case study 0011](case-studies/0011-qa-teardown-and-rebuild-drill.md))
  4. verify, at the new revision's own address: `/version` is answered by this run's revision and reports the commit the image was built from (OPS-03), and `/health/ready` returns 200 (OPS-02) within 10 minutes, otherwise the deployment fails. Azure must also report that the revision runs exactly the deployed digest, so a rebuilt image with the same commit can't pass
  5. in prod, run the Bruno requests tagged `smoke` against the new revision's own address (TH-02, DM-01). They are read-only, so they're safe on the shared database
  6. switch (DEP-12): all traffic to the new revision, checked at the public address, then the previous revision is turned off. If a check before the switch fails, the new revision is turned off instead, and visitors never reached it
  7. point the environment's scheduled Jobs (JOB-03, DM-03; prod only) at the same digest, and check Azure reports it. A Job left on the old image would run old code against the new schema, so a failure here fails the deploy
  8. record the deployment in the E2E tests' environment file (DEP-08), including the revision, whose history is the environment's release history (DEP-09)
- **DEP-05** **Deployment record:** every deploy job runs in a GitHub Environment (`dev`, `qa`, `prod`), so GitHub records each deployment with its commit, time and who started it. The job summary records the digest. Prod's deployment history is the list of rollback targets.
- **DEP-06** **Rollback:** `promote-prod.yml` accepts an optional digest. When it's given, that digest must have run in prod before: it must appear in the history of prod's deployment record (DEP-08), which every prod deploy commits. It goes through the same deploy steps as a normal promotion. Faster still, **switch back** (`finish-prod-staging.yml`) turns on again the revision prod ran before the current one, found in prod's deployment record (DEP-08), and moves visitors back to it: it starts no new revision and runs no migrations, but checks and smoke-tests it at its own address first, then switches and records as DEP-04 steps 6 to 8. It refuses while a staged version is on, so only one version waits at a time. It needs a record with a revision, so it reaches back only to releases deployed blue/green. Rollback replaces the image only, never the database: it's safe because migrations are backward compatible (DB-03). A drill on 2026-12-19 rolled prod back one build and forward again, and confirmed a build that never ran in prod is refused ([case study 0010](case-studies/0010-prod-rollback-drill.md)).
- **DEP-07** **Image retention:** images that have been deployed to prod are never deleted from GHCR, so every rollback target stays available.
- **DEP-08** **Environment files** ([ADR 0019](adr/0019-record-deployments-in-environment-files.md)): each environment's non-secret test settings live in a committed file, `tests/ContractDemo.E2E/environments/<env>.json`: the base URL, the environment name the app reports, and the last deployment: its **kind** (`deploy` on dev; `promotion`, `rollback`, `staged promotion` or `switch back`), version, commit, digest, revision (DEP-12), time, workflow run, the **reason** the gate or caller gave (with QA's test result), and, only when the prod test gate was overridden, `testGateOverride` with who and why (DEP-03). Once visitors have been switched to it (DEP-04 step 6), the workflow rewrites the base URL and deployment, and commits the file to `main` as `github-actions[bot]` with `[skip ci]`. The tests choose a file with `TEST_ENV` and check the app against it, for example the footer (UI-04), never against what the app reports about itself. Secrets are never in these files.
- **DEP-09** **Versions and release history:** each published image is identified by its version (CI-08). CI tags the image `<version>` in GHCR (CI-04) and tags the commit it was built from `v<version>` in git (for example `v0.2.17`), so `git checkout v0.2.17` gives the source of the image that reports 0.2.17 at `/version`. One tag per image, made when it is published, never per environment. The git tag is made with GITHUB_TOKEN, which GitHub refuses for a commit that changes a workflow file once that commit is no longer a branch head; a tag is a label, not a gate, so a refused tag warns and the job summary gives the command to add it by hand. **What ran where** is the deployment records (DEP-08): the deploy workflow commits an environment's record once per deployment, so the record's git history is that environment's release history, printed by `scripts/release-history.sh <env>` with each deployment's kind, and any override flagged. The bot's commit message names the kind too (`Record prod rollback: …`), so git history alone tells a rollback from a promotion. Records before 2026-12-22 have no kind. (Until 0.37 QA and prod releases also got `qa-<version>` and `prod-<version>` tags; `qa-0.2.16` and `prod-0.2.16` remain, and none are made now.)
- **DEP-10** **Testing an environment:** `test-environment.yml` runs the Bruno API tests, then the Playwright suite, then the ZAP baseline scan (SEC-01) against dev or QA, with the environment's secrets from its GitHub Environment. `promote-qa.yml` starts it after every QA deploy; it can also be started by hand, for example to rerun after fixing a test. It takes the digest under test; started by hand with no digest, it looks up the one the environment runs and starts a run for it, because a run's name is fixed when it starts. Then it:
  1. refuses to run unless the environment's deployment record shows that digest and its `/version` reports the record's commit, so a run can't be named for a build the environment isn't running
  2. takes the tests from `main`, so a rerun picks up fixed or new tests. The latest run decides, so a new test that fails blocks a build that passed before
  3. shares the deploy job's concurrency lock for the environment, so a deploy can't change the environment mid-test, and checks `/version` again afterwards
  4. runs Bruno first: it takes about a minute against Playwright's twelve, so a broken API fails the run early. The ZAP scan runs last and takes a few minutes. Any of the three failing fails the run, so the prod gate (DEP-03) needs all three
  5. removes secrets from every report, then uploads Bruno's HTML and JUnit reports, Playwright's HTML report with failure screenshots and traces, and ZAP's HTML and JSON reports, as artifacts; on QA it also publishes the Allure report (DEP-14)

  Prod isn't tested this way: the Playwright suite resets data through test hooks, which prod doesn't have (TH-01). Prod gets smoke tests instead (TH-02).
- **DEP-11** **Prod approval** ([ADR 0016](adr/0016-separate-promotion-workflows.md), updated 2026-12-19): the `prod` GitHub Environment has a required reviewer, so the deploy job of `promote-prod.yml` and `stage-prod.yml`, and the job of `finish-prod-staging.yml`, wait until a reviewer approves them, and GitHub records who approved and when. GitHub can't limit who may start a workflow, so the reviewer list is what decides who can release to prod. The gate (DEP-03) runs before the job enters the environment: the approver sees QA's test result first, and a build the gate refuses never asks for approval. An override (DEP-03) and a rollback (DEP-06) need the same approval. Admin bypass is off, so the rule applies to repository admins too. Self-review is allowed, because on a one-person project whoever starts a promotion is the only possible approver. `qa` has no reviewer: its test job (DEP-10) runs in the `qa` environment, so a reviewer would also hold every QA test run.
- **DEP-12** **Blue/green** ([ADR 0025](adr/0025-blue-green-deploys.md)): the Container Apps run in multiple-revision mode. A deploy pins all traffic to the revision serving visitors, by name, then starts the new revision next to it with no traffic, so visitors don't notice a deploy, and a broken build never reaches them. Every revision has its own address, where the deploy checks it (DEP-04) and a person can try it. Traffic always goes 100% to one revision; it is never split. Terraform creates the app and ignores its traffic afterwards: the deploy owns it, as it owns the image. Terraform keeps the last 10 turned-off revisions (`max_inactive_revisions`); unset, Azure deleted them by itself, including a switch-back target ([case study 0013](case-studies/0013-blue-green-deploys-on-prod.md)). After the switch, the previous revision is **turned off** (deactivated, not deleted), so it costs nothing and switch back (DEP-06) can turn it on again. Prod has two ways to release:
  - **Promote to prod** (`promote-prod.yml`) stages and finishes in one run: it switches automatically, once the smoke tests pass on the new revision. These run in the deploy job, which holds the Azure sign-in, so their npm packages are installed from the lock file with install scripts off
  - **Stage prod** (`stage-prod.yml`), then **Finish prod staging** (`finish-prod-staging.yml`): Stage prod runs the same gate, approval, deploy, checks and smoke tests, then stops, leaving the new revision on with no visitors, at its own address, given in the run summary, for a person to try. Finish prod staging, approved again (DEP-11), switches visitors to it, or discards it. It finds the staged revision in Azure, never from typed input: the one revision on besides the live one, whose name (`<app>--run-<run id>-<attempt>`) must point to a successful Stage prod run from `main`, running one of the project's images by digest. Before switching it checks and smoke-tests it again, since it may have waited hours. The deployment record links the Stage prod run. A staged revision costs a second running copy until it's switched to or discarded; any later deploy turns it off

  Dev and QA always switch automatically, without the smoke tests: their full test runs (DEP-10) follow. Only one of the three prod workflows runs at a time, from the gate to the record; a Finish prod staging run waiting for approval holds the others back. Anything done on the new revision before the switch, by tests or by hand, is real data in the shared database, which visitors see straight away and switching back doesn't undo, so the smoke tests are read-only and manual checks should change as little as possible (DB-03).
- **DEP-13** **GitHub Releases:** after every recorded prod deployment (Promote to prod, Finish prod staging), [`prod-release.yml`](../.github/workflows/prod-release.yml) publishes a GitHub Release for the version prod now runs, on its `v<version>` tag (DEP-09; made there if CI's tag is missing), and marks it **Latest**, so Latest always names what prod runs, even after a rollback or switch back to an older version. One release per version. Its notes, from `scripts/release-notes.sh prod`, are built only from prod's deployment records (DEP-08): the version, commit and image digest; every commit since the build prod ran before this version first arrived; and every prod deployment of it, with its kind, reason and any test-gate override. Each deployment rewrites the notes, so a later rollback to the version adds a row. A release is a label, not a gate: if GitHub refuses, the job warns and passes, and the workflow can be run by hand to rebuild it.
- **DEP-14** **Test reports** ([ADR 0026](adr/0026-published-test-reports.md)): every QA test run (DEP-10) publishes an [Allure Report](https://allurereport.org) of its Bruno and Playwright results to GitHub Pages, at [iangchan.github.io/QAsample](https://iangchan.github.io/QAsample/), replacing the previous one. It shows each test's result, steps, error and, for a failed UI test, the screenshot Playwright takes when a test fails, plus the history of earlier runs: trends, each test's past results, and the tests Allure counts as **flaky** (needed a retry to pass in 10% or more of the last 30 runs). A Bruno request is one test, its checks its steps. History lives only in the published site: each run downloads `history.jsonl` from it, adds a line and publishes it again (up to 100 runs); a missing file starts a new history, and any other download failure skips the report rather than lose the history. Two QA runs finishing close together could drop one run's line; QA runs are rare enough to accept that. Dev runs aren't published. The report never decides the run's result: building or publishing it carries on past a failure with a warning, since the prod gate reads the run's result.

  **No secrets in reports.** The repository is public, so artifacts can be downloaded by anyone signed in to GitHub, and the report is published. Playwright records typed text (a password at sign-in) in its HTML report's step names (`Fill "..."`) and in traces, which also hold request headers (the test-hooks key, sign-in cookies, bearer tokens) and request and response bodies. Before anything is uploaded, `scripts/ci/scrub-test-reports.py` goes through every report file, including inside zips (traces, and the HTML report's embedded data), and removes the seed password and test-hooks key in any encoding, those headers, saved cookies, password-field values and anything shaped like an access token; then it scans again, and if anything is left the run fails and nothing is uploaded. The published report also leaves traces out and hides every typed value in step names (Playwright names a step `Fill "..."` without naming the field, so a made-up password for a new user would show). `scripts/ci/test_scrub_test_reports.py`, run by CI (CI-01), checks the scrubber against a made-up report with every kind of secret.

---

## 11. Non-functional requirements

| ID | Requirement |
|---|---|
| **NFR-01** | Contract list API p95 < 300 ms and error rate < 1% at 50 concurrent users, against QA with the `large-dataset` scenario (5,000 contracts), once the app is warm |
| **NFR-02** | Cold start to first successful response < 30 s with the database already awake. When the Azure SQL free tier is resuming from auto-pause, < 90 s (see OPS-06) |
| **NFR-03** | No high or critical vulnerabilities in the container image (Trivy, CI-03) or in the OWASP ZAP baseline scan (SEC-01) |
| **NFR-04** | WCAG 2.2 AA with zero axe-core serious/critical violations on all screens |
| **NFR-05** | Latest Chromium, Firefox and WebKit |
| **NFR-06** | No secrets in the repository. Runtime secrets come from Key Vault through managed identity |
| **NFR-07** | Unit test line coverage ≥ 80% for Domain and Application, enforced in CI with higher floors where coverage is already higher (CI-11). Integration tests were dropped ([ADR 0022](adr/0022-no-integration-test-layer.md)); the API and UI suites cover Web and Infrastructure but don't feed this measure |

---

## 12. Seed data

- **SD-01** Baseline: one organization; for each role, and for Author + Approver (separation-of-duties tests), at least one active and one deactivated user, so every role and status combination exists. Viewer, Author and Approver have two active users and a deactivated "3" (`viewer3`, `author3`, `approver3`); Reviewer, Admin and Author + Approver have one active user and a deactivated "2" (`reviewer2`, `admin2`, `author.approver2`); and ~30 contracts covering every status and type, including values just below, at and above $50,000.
- **SD-02** Named scenarios: `expiring-contracts` (contracts at each BR-08 boundary relative to the current clock), `large-dataset` (5,000 contracts for load and pagination tests).
- **SD-03** The local seed password lives in the repo's example config (`compose.yaml`) and is used nowhere else. Every deployed environment (dev, QA and prod) has its own seed password, generated by Terraform and kept only in that environment's Key Vault; prod's is shown on its sign-in page (DM-01), while dev's and QA's stay private.

---

## 13. Open questions

1. ~~Final product name, to replace "ContractHub".~~ Resolved in v0.8: **ContractDemo**.
2. Should Reviewers also see Drafts (e.g. to help Authors prepare), or keep Drafts private to the owner? Currently private.
3. ~~Is a dashboard needed in MVP, or can it come after the contract list?~~ Resolved: the MVP has one (§9.3, UI-05).
4. Should the $50,000 threshold be configurable per environment (useful for tests) or fixed in code?
5. ~~Should prod demo accounts be able to create and transition contracts (more fun for visitors, reset nightly) or be read-only?~~ Resolved in v0.40: they keep full permissions, and the reset is weekly (DM-01, DM-03). Admin1 can't deactivate itself, so an Admin account always stays usable.

---

## Change history

| Version | Date | Change |
|---|---|---|
| 0.1 | 2026-11-26 | Initial draft |
| 0.2 | 2026-11-26 | Admin functions removed from the API (UI only: RB-08, API-04). Test layers table added, with Bruno CLI for API functional tests. New Database section, appended as §11 (platform rules, ER diagram, table definitions). BR-06 fixed so auto-renew uses the initial term and respects the 10-year cap; `InitialEndDate` added |
| 0.3 | 2026-11-26 | Database moved to §5, directly after the Domain model; later sections renumbered (lifecycle is now §6, interfaces §9, environments §10). Load testing switched from NBomber to Apache JMeter |
| 0.4 | 2026-11-26 | ARCH-01 corrected: only contract use cases are shared by UI and API; Admin use cases are UI only. Draft delete (LC-12) added to the lifecycle diagram |
| 0.5 | 2026-11-27 | Synced with the Phase 1 build. The audit-table DELETE restriction applies in production only (the test-hook reset needs it elsewhere). 428 for a missing If-Match. Contract ids are Domain-assigned GUIDs. `DataProtectionKeys` table added. Test clock `PUT` body documented |
| 0.6 | 2026-11-27 | Architecture decision records written in `docs/adr/` (0000–0014); §2 now links to them instead of saying they're still to be written. No requirement changes |
| 0.7 | 2026-11-27 | Phase 2: new §10.5 Continuous integration (CI-01 to CI-06). ADR 0015 (pinning CI dependencies) proposed |
| 0.8 | 2026-12-09 | Product renamed from ContractHub to **ContractDemo** (open question 1 resolved): UI, container image (`ghcr.io/iangchan/contractdemo`), Azure resource names, token issuer and audience, cookie and database names. Code projects and namespaces keep `ContractHub.*`. No requirement changes |
| 0.9 | 2026-12-11 | New §10.6 Deployment, promotion and rollback (DEP-01 to DEP-07, [ADR 0016](adr/0016-separate-promotion-workflows.md)): three workflows, QA and prod promoted manually from what the previous environment is running, prod gated on QA tests with a recorded override, rollback by digest. §10.1 deploy triggers updated. DB-03 notes that it makes rollback safe |
| 0.10 | 2026-12-11 | Synced with the deploy pipeline build: DB-02's migration script ships inside the image instead of as a CI artifact; DEP-04 adds the temporary SQL firewall rule and verifies by commit |
| 0.11 | 2026-12-11 | Code projects, namespaces and the solution renamed from `ContractHub.*` to `ContractDemo.*`, completing the v0.8 rename. No requirement or database schema changes |
| 0.12 | 2026-12-11 | UI end-to-end tests move from Playwright C# to **Playwright TypeScript** in `tests/e2e/` ([ADR 0018](adr/0018-playwright-typescript.md)), for general SDET roles. No requirement changes |
| 0.13 | 2026-12-12 | New DEP-08 ([ADR 0019](adr/0019-record-deployments-in-environment-files.md)): the deploy workflow records each deployment in a committed environment file, which the E2E tests use as the expected build; DEP-04 gains step 5. The E2E project's path is `tests/ContractDemo.E2E/` (was written as `tests/e2e/`) |
| 0.14 | 2026-12-12 | OPS-03: `/version` drops `imageDigest` (never populated: an image can't contain its own digest) and adds `revision`. DEP-04 step 4 now checks the digest at the source: Azure must report that the revision answering `/version` runs the deployed digest |
| 0.15 | 2026-12-13 | DEP-04 step 2: migrations sign in with the Azure CLI login only, after a deploy failed on an AWS-hosted runner ([case study 0003](case-studies/0003-deploy-failed-on-aws-hosted-runner.md)) |
| 0.16 | 2026-12-13 | New CI-07: changes to docs, Markdown or E2E tests still run build and unit tests, but build no image, so they get no new version or dev deploy. DEP-01: dev deploys only commits CI published an image for |
| 0.17 | 2026-12-13 | CI-07 now builds an image only when an image input changes (an allowlist matching the Dockerfile), not for any non-docs change. New CI-08: the version is `0.2.<commits that changed an image input>` instead of `0.1.<CI run number>`. OPS-03: `/version` adds `ciRunNumber` |
| 0.18 | 2026-12-13 | AUTH-05: demo accounts are exempt from lockout. AUTH-06: the per-IP sign-in limit goes from 10 to 60 per minute and becomes a per-environment setting, so several people on one network (or a test suite) aren't blocked |
| 0.19 | 2026-12-13 | SD-01: an active and a deactivated seeded user for every role and for Author + Approver. New deactivated `viewer3`, `author3`, `approver3` and `author.approver2`; `reviewer2` and `admin2` are now deactivated; `inactive.user` is gone |
| 0.20 | 2026-12-13 | AUTH-08 (new): email addresses must be on a dotted domain. DM-02: every seeded account is a demo account. Both fix bugs the E2E tests found (case study 0002) |
| 0.21 | 2026-12-13 | UI-05 (new): the dashboard counts the contracts waiting on the user, and each list shows its total and a "View all" link instead of silently showing only 5; the dashboard links to all and to past contracts. SR-01: the web contract list gets counterparty, value, date range, owner and "Needs my action" filters, for finding old contracts in an audit |
| 0.22 | 2026-12-13 | SR-01: the web status filter becomes a dropdown with + and a list of selected statuses, replacing a multi-select box that hid its selections and needed Ctrl/Shift (case study 0005). UI-06 (new): every date is shown and entered as YYYY-MM-DD |
| 0.23 | 2026-12-13 | §1: email notifications move from out of scope to Phase 2 (Mailpit in dev/QA, a real provider in prod); notifications stay in-app only for now. UI-07 (new): after returning or rejecting a contract, the Reviewer or Approver goes to their dashboard instead of a "Not found" page, a bug the lifecycle E2E tests found. Found by the form validation E2E tests: forms now reject dates not in YYYY-MM-DD (UI-06; "01/02/2027" was silently saved as 2 January), and report every broken field at once, including the CT-02/CT-03 rules (CT-06; they used to appear only after the first round of errors was fixed), in the same wording whether the browser or the server catches them. §4.2 User: the field rules written down; the new-user form also reports every broken field at once. Renewing with a date not in YYYY-MM-DD says so, instead of "must be after the current end date". A contract search filter that can't be read is named in the error and kept as typed. Case study 0006 |
| 0.24 | 2026-12-13 | AU-04: a sign-in entry no longer records the text typed as the user name, which could be a password typed in the wrong box and was readable by every Admin. It records the matched account's own user name. Found in a review of the audit-log test coverage. AU-01: only sign-ins on a real account are audited; one whose user name matches no account goes to the application logs. AU-02: Changes names statuses and contract types instead of storing their numbers ("from":2 meant nothing to an Admin, and would point to the wrong status if the list were reordered), a bug the audit-log E2E tests found. Entries written before this keep their numbers |
| 0.25 | 2026-12-14 | UI-02: field errors are tied to their fields for screen readers (`aria-invalid`, `aria-describedby`), and a page showing refused input has a title starting "Error: ". Before, a screen reader heard only the page title after a failed save, with nothing to say what went wrong or where. The Return for changes button's text now has enough contrast (it was yellow on white). Both found by the new accessibility E2E tests |
| 0.26 | 2026-12-14 | §10.1: prod keeps one warm replica instead of scaling to zero, so visitors don't wait for the app to start. The database can still auto-pause. When its free allowance runs out, the dev and prod databases bill for the extra and QA's pauses (ADR 0002 updated) |
| 0.27 | 2026-12-14 | Synced with the promotion workflows. DEP-02: the digest to promote comes from the source's deployment record, checked against its `/version`, instead of from Azure, so promoting never signs in as the source environment's identity. DEP-03: the gate reads runs of `test-environment.yml` named for the digest. DEP-06: a rollback target must appear in the history of prod's deployment record |
| 0.28 | 2026-12-15 | New DEP-10: `test-environment.yml` runs the Playwright suite against dev or QA, and `promote-qa.yml` starts it after every QA deploy (Bruno joins it later). DEP-01 describes a release end to end. DEP-03: only test runs from `main` count. New DEP-09: QA and prod releases are tagged `qa-<version>` and `prod-<version>`; DEP-04 step 5 adds the tag |
| 0.29 | 2026-12-15 | New CI-09: CI checks Terraform formatting and validates every root module, with no Azure credentials. Plans and applies stay manual; running `terraform plan` on pull requests was dropped (ADR 0003 updated) |
| 0.30 | 2026-12-15 | §2: the Bruno collection in `tests/api/` is YAML (OpenCollection), not `.bru` files; how it handles data, secrets and the prod smoke run. Not in the pipeline yet |
| 0.31 | 2026-12-17 | §2: the Bruno collection gains a security folder (SQL injection, mass assignment, unsigned tokens, OPS-07 headers). API-02 spells out the codes for framework errors (401, unknown path 404, 415) and rules out stack traces and database errors in error bodies |
| 0.32 | 2026-12-17 | CI-07: a push is compared with the last commit whose CI run on `main` succeeded, not the previous tip. A rejected workflow run had left the API-02 fix unbuilt, because the next push saw only a workflow change. New `scripts/ci/test-image-changes.sh` tests the comparison |
| 0.33 | 2026-12-17 | CI-07 is content-addressed (ADR 0020): CI builds when GHCR has no image for the content key of the image inputs, replacing the base-commit comparison of 0.32, which also missed the API-02 fix because a successful run doesn't mean an image was published. CI-04: manual runs on `main` publish too, and images get a `content-<key>` tag. DEP-01: a revert gets the existing image of its content. The image-input list moves to `scripts/ci/image-inputs.sh` |
| 0.34 | 2026-12-17 | §10.1: `ASPNETCORE_ENVIRONMENT` is a behaviour profile. Dev moves from `Development` to `Staging`, like QA, and Terraform no longer allows `Development` in a deployed environment. OPS-07: HSTS in every deployed environment. The Bruno security tests found dev sending no HSTS header, because ASP.NET leaves it out in Development (and shows stack traces). (Row added in 0.35; it was missed when 0.34 was committed) |
| 0.35 | 2026-12-17 | DEP-10: `test-environment.yml` runs the Bruno API tests before Playwright, and either failing fails the run, so the prod gate (DEP-03) now needs both, as it always said. Bruno's reports are kept as an artifact |
| 0.36 | 2026-12-17 | DEP-09: release tags are made with the release GitHub App's token, since GITHUB_TOKEN can't tag a commit that changes a workflow file (promoting 0.2.17 to QA failed on this), and a tagging failure warns instead of stopping the tests |
| 0.37 | 2026-12-17 | DEP-09 replaced: no more `qa-<version>`/`prod-<version>` tags (and no release GitHub App); each published image gets a `<version>` image tag and a `v<version>` git tag from CI (CI-04), and each environment's release history is its deployment record's git history, printed by `scripts/release-history.sh`. DEP-04 step 5 no longer tags |
| 0.38 | 2026-12-17 | DEP-03: the prod gate ignores cancelled and skipped test runs. A duplicate QA test run, cancelled after the real one passed, had become the newest run for 0.2.17 and would have blocked it |
| 0.39 | 2026-12-17 | New CI-10: gitleaks scans the whole git history on every change. The first full scan (74 commits) found 7 matches, all public placeholders or a secret's name, now allowlisted by exact value; no real secret |
| 0.40 | 2026-12-17 | Prod demo data ([ADR 0021](adr/0021-scheduled-jobs-run-the-app-image.md)). DM-01: the sign-in page lists one demo account per role and the shared password, in prod only (demo mode); demo accounts keep full permissions (open question 5 resolved). DM-03 and DB-11: the demo reset is weekly (Mondays 05:00 UTC), not nightly. JOB-01 and JOB-03: the daily job runs at 06:00 UTC as a scheduled Container Apps Job in prod only, using the app image in job mode (`--job daily`); dev and QA keep using the test hook. DEP-04 gains a step that moves the scheduled Jobs to the new image, and prod promotions end with the Bruno smoke tests |
| 0.41 | 2026-12-18 | DB-05, AU-03, DM-03: the demo reset signs in as a separate maintenance identity, the only database user allowed to delete audit entries, so it can clear audit history while the app's identity keeps its DENY. The first reset in prod failed on that DENY, as AU-03 intends |
| 0.42 | 2026-12-19 | New DEP-11: the `prod` GitHub Environment has a required reviewer, so every prod deploy, including overrides and rollbacks, waits for approval after the gate passes. Admin bypass is off; self-review is allowed (one-person project). `qa` has none, since its test runs share the environment. DEP-01 mentions the approval. New CI-11: CI shows unit-test coverage per assembly in the job summary and fails if Domain (95% lines, 88% branches) or Application (80%, 72%) drop below their floors, enforcing NFR-07 |
| 0.43 | 2026-12-19 | §9.2: Playwright tests for the Swagger UI page (renders with no policy violations or script errors, documents exactly this table's operations and no test hooks, "Try it out" works). Added after the Swashbuckle 11 upgrade, which nothing tested |
| 0.44 | 2026-12-19 | ADR 0022: no separate integration-test layer. §2 drops the Integration row and says why; ARCH-01, DB-01, §5.3, §10.5 and NFR-07 no longer mention integration tests. NFR-07's coverage is unit tests only. The `CHECK` constraints and simultaneous reference numbers (CT-01) are recorded as untested |
| 0.45 | 2026-12-19 | DEP-06 records the first rollback drill on prod (case study 0010): back to 0.2.18 and forward to 0.2.21, and a refused rollback to a build prod never ran |
| 0.46 | 2026-12-20 | §2: the Bruno runner resets the data before a run (not in prod), so the collection no longer depends on an earlier Playwright run. CI-10: the GHCR secret name in the gitleaks allowlist is now only in history. Every environment pulls the public image without registry credentials (ADR 0006 updated). All three found by a teardown and rebuild of QA (case study 0011) |
| 0.47 | 2026-12-20 | DEP-04: every deploy creates a new revision named after its run, and verification waits for that revision, so a deploy can be retried over a failed one (case study 0011). New CI-12: CI fails an image whose OpenAPI description differs from the committed `docs/openapi.json`, which §6 now links |
| 0.48 | 2026-12-20 | §2: the JMeter load tests are defined: LT-01, the contract list at 50 users with no pauses (NFR-01), and LT-02, simultaneous creates never sharing a reference number (CT-01, §5). They run by hand and every Sunday from their own workflow and only report, instead of running before the prod gate and failing the pipeline; DEP-03 says the gate doesn't include them. The runner stops early if a first sign-in and create, or the warm-up, fail. First run on QA (0.2.21): LT-02 passed; LT-01 failed at p95 1,941 ms with no errors, with the database at 100% CPU and the app at about half of its 0.5 CPU |
| 0.49 | 2026-12-20 | LT-01 links case study 0012: the first GitHub Actions run agreed with the first run (p95 1,926 ms, no errors), at about 45 requests a second whether 5 or 50 users sent them, with QA's database at 100% CPU and the app at about 0.2 of its 0.5 CPU. §2: a run takes about 10 minutes, not 12 |
| 0.50 | 2026-12-20 | New SEC-01 (§2): the ZAP baseline scan of the web UI, signed in as a read-only user, runs last in the environment test run, so DEP-03's gate and DEP-10 now include it; it fails on high-risk findings (NFR-03). First scan of QA (0.2.21): no high or medium findings; one low (the anti-forgery cookie has no `Secure` flag) and three informational |
| 0.51 | 2026-12-20 | AUTH-02: the sign-in and anti-forgery cookies are `HttpOnly`, and `Secure` over HTTPS. The anti-forgery cookie wasn't: ASP.NET leaves the flag off it by default, and the first ZAP scan (SEC-01) found it |
| 0.52 | 2026-12-21 | SEC-01: a rule set to FAIL in `zap-rules.tsv` fails the run whatever its risk, so a fixed finding can't come back; the cookie rule is the first. QA's test run on 0.2.22 confirmed the fix: no high, medium or low findings, three informational |
| 0.53 | 2026-12-21 | OPS-04 rewritten ([ADR 0023](adr/0023-push-metrics-to-grafana-cloud.md)): metrics are pushed to Grafana Cloud with OpenTelemetry once a minute instead of served at `/metrics`, and none queries the database. Defines the sign-in, contract action and daily unique visitor metrics; visitors are counted without keeping IP addresses. Contracts by status and job metrics are deferred |
| 0.54 | 2026-12-21 | New OPS-08 (prod's cost budget) and OPS-09 (alerts and an uptime check from Grafana Cloud, [ADR 0024](adr/0024-alerts-and-uptime-check-in-grafana.md)). OPS-04: the app reports every seeded demo account's sign-in counts at 0 on start, so the first sign-in after a restart is counted; failed sign-ins on author1 in prod had shown 0 |
| 0.55 | 2026-12-21 | New SEC-02 (stored XSS: saved text is shown as text everywhere, checked by a Playwright test) and UI-08 (Title Case for all short interface text, following SAP Fiori: titles, headings, column headers, labels, buttons, links, navigation, options and status names; sentence case for messages and help text). DM-01: the demo password stands alone on its line with a Copy button. The sign-in form and the demo accounts sit side by side from tablet width up, so the page fits a laptop screen |
| 0.56 | 2026-12-21 | New DEP-12 ([ADR 0025](adr/0025-blue-green-deploys.md)): blue/green deploys. The new revision starts with no traffic and is verified at its own address; prod's smoke tests run there before the switch, and a prod promotion can switch automatically or after a second approval. The previous revision is turned off after the switch. DEP-04 reordered to match. DEP-06 adds switch back. DB-03: new values a previous release can't read take two releases |
| 0.57 | 2026-12-21 | DEP-12: prod's two release paths are separate workflows instead of a choice in one: Promote to prod switches automatically; Stage prod deploys without switching, for trying by hand, and the new Switch prod switches to it or discards it. Switch back moves from Promote to prod to Switch prod (DEP-06). The gate is shared (`prod-gate.yml`). DEP-01 lists the workflows |
| 0.58 | 2026-12-22 | DEP-12: `switch-prod.yml` renamed `finish-prod-staging.yml` ("Finish prod staging"), since it also discards; Promote to prod stages and finishes in one run. Every environment keeps 10 turned-off revisions, after Azure deleted one during the first prod test ([case study 0013](case-studies/0013-blue-green-deploys-on-prod.md)) |
| 0.59 | 2026-12-22 | DEP-08: each deployment record has its kind (deploy, promotion, rollback, staged promotion, switch back), the reason the gate gave, and any test-gate override (who and why); DEP-03's override is now in the record, not only the job summary. DEP-09: `release-history.sh` shows the kind and flags overrides, and the record's commit message names the kind. Closes case study 0010's gap that a rollback looked like a promotion |
| 0.60 | 2026-12-22 | New DEP-13: a GitHub Release per prod version, published after each prod deployment and marked Latest, with notes from the deployment records (`scripts/release-notes.sh`) |
| 0.61 | 2026-12-22 | DB-10: named `Tenant` and `SoftDelete` filters; the tenant filter fails closed (no tenant, no contracts) and has no "or no tenant" branch, so list queries can use the `OrganizationId` indexes. §4 indexes: `(OrganizationId, EndDate)` and `(OrganizationId, Value)`. Found with Query Store on QA during LT-01; measured locally at 471 → 163 ms of database CPU across the ten LT-01 requests (case study 0014) |
| 0.62 | 2026-12-22 | New DEP-14: QA test runs publish an Allure report (history, trends, flaky tests, failure screenshots) to GitHub Pages; every report is scrubbed of secrets before upload, and the run fails if any are left. DEP-10 and CI-01 updated to match. The Bruno suite gains `contracts/role-matrix/` (34 requests): every role the §3.2 matrix denies tries each contract action at each status (RB-03, RB-04) |
| 0.63 | 2026-12-22 | Documentation review, no behaviour change. §2: unit tests are xUnit v3 only; Bruno runs after every QA promotion and by hand on dev, not after each dev deploy. §10.1: dev builds an image only when the app changes (CI-07). §10.6 no longer says "three workflows". CI-05: the repo is public, so CodeQL runs. SD-03: every deployed environment's seed password is generated into its Key Vault; only the local one is in the repo. Open question 3 (a dashboard in MVP) resolved |
| 0.64 | 2026-12-23 | New DM-04 (a banner on every page in the hour before the weekly demo reset) and OPS-10 (a weekly report of prod's visitors and activity, emailed by Grafana just before the reset) |
