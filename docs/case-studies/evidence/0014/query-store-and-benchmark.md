# Query Store on QA, and the local benchmark

## Query Store on QA during LT-01 (0.2.26), 2026-12-22 04:00 UTC hour

Read with Azure's Query Performance Insight API (`topQueries`, read-only; no firewall change).
Times are averages per run, from the hour's total duration.

| Query id | What | Runs | Avg duration |
|---|---|---|---|
| 113 | Text search: the page | 3,546 | ~570 ms |
| 112 | Text search: the count | 3,546 | ~555 ms |
| 343 | Sort by counterparty, 100 per page | 1,738 | ~600 ms |
| 337 | Sort by end date, page 150 | 1,805 | ~570 ms |
| 78 | Default list (newest first) | 1,779 | ~490 ms |

Every one of them contained the old tenant filter:

```sql
WHERE [c].[IsDeleted] = CAST(0 AS bit)
  AND (@ef_filter__p2 = CAST(1 AS bit) OR [c].[OrganizationId] = @ef_filter__TenantId)
  ...
```

The new code (0.2.27) sends, captured from a local run:

```sql
WHERE [c].[IsDeleted] = CAST(0 AS bit) AND [c].[OrganizationId] = @ef_filter__TenantId ...
```

## Local benchmark

SQL Server 2022 Developer in podman (2 GB), seeded with the app's `large-dataset` scenario:
5,030 contracts, one organization, as on QA. Each of LT-01's ten list requests is a count plus a
page, sent with `sp_executesql` as EF Core does, 40 times; database CPU per request, from
`sys.dm_exec_requests`. Script: [local-benchmark.py](local-benchmark.py).

| Request | Old filter | New filter | New filter + 2 indexes |
|---|---|---|---|
| Default list | 71.9 ms | 4.4 ms | 3.8 ms |
| Status = Active | 62.0 ms | 3.3 ms | 3.3 ms |
| Two statuses and a type | 4.6 ms | 5.3 ms | 5.5 ms |
| Counterparty contains | 26.8 ms | 26.6 ms | 26.4 ms |
| Text search | 48.9 ms | 47.2 ms | 47.0 ms |
| Reference-number prefix | 47.9 ms | 47.2 ms | 48.2 ms |
| Value range, highest first | 56.0 ms | 51.6 ms | 3.6 ms |
| 100 per page by counterparty | 76.7 ms | 6.0 ms | 6.0 ms |
| Page 150 by end date | 76.5 ms | 73.1 ms | 12.9 ms |
| Expiring soon | 5.7 ms | 5.8 ms | 6.0 ms |
| **All ten** | **477 ms** | **271 ms** | **163 ms** |

(The "old filter" column in the second run, with the indexes, totalled 471 ms.)

## Tenant isolation on the same database

A second organization with one overdue Active contract, added directly in SQL:

| Check | Result |
|---|---|
| admin1 searches for it | 0 results |
| admin1 opens it by id | 404 |
| Anonymous contract list | 401 |
| Daily job (system, no tenant) | Expired it: Active → Expired |
