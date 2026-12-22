# Case study 0014: a tenant filter that defeated every index, shipped through a staged release

> **Date:** 2026-12-22 (UTC) · **Status:** shipped as 0.2.27. List queries use their indexes again, and the tenant filter now fails closed. LT-01 still misses its target, as the text searches now take most of the database's CPU. The release was the first real build through Stage prod and Finish prod staging, and the first switch back across a database migration. Both worked.
> **Evidence:** [Query Store and the local benchmark](evidence/0014/query-store-and-benchmark.md) · [load tests before and after](evidence/0014/load-tests.md) · [benchmark script](evidence/0014/local-benchmark.py) · [run timings](evidence/0014/run-timings.txt) · runs: [load test before 50970843231](https://github.com/iangchan/QAsample/actions/runs/50970843231), [after 51055817135](https://github.com/iangchan/QAsample/actions/runs/51055817135), [QA tests 51053369385](https://github.com/iangchan/QAsample/actions/runs/51053369385), [Stage prod 51063566729](https://github.com/iangchan/QAsample/actions/runs/51063566729), [switch to staged 51069110572](https://github.com/iangchan/QAsample/actions/runs/51069110572), [switch back 51073290271](https://github.com/iangchan/QAsample/actions/runs/51073290271), [switch back again 51074239488](https://github.com/iangchan/QAsample/actions/runs/51074239488)

## Summary

[Case study 0012](0012-load-test-found-database-limit.md) found that the contract list's load test (LT-01) is limited by the database: its CPU sat at 100%, and p95 was about 2 seconds against a 300 ms target. It suggested Query Store to find out which queries cost the most.

Query Store found one cause behind all five of the costliest queries: the tenant filter (DB-10). It said "no tenant, **or** this organization", and SQL Server builds one plan that has to work both ways. So it couldn't use any of the indexes that start with the organization, and every list request read and sorted all 5,000 contracts.

The fix splits DB-10 into two named filters. The tenant filter is now a plain "this organization", and it **fails closed**: with no tenant, it matches nothing. Before, it matched every organization. Two indexes were added for sorting by end date and by value. Locally, the ten LT-01 requests went from 471 ms to 163 ms of database CPU. On QA, the load test handled 35% more requests, and most list requests took half the time. p95 only fell from 2,019 to 1,852 ms. The test has no pauses, so the database stays at 100% either way, and text search, which no ordinary index can help, is now most of its work. The owner judged that good enough for a demo.

0.2.27 then went to prod through the manual path: Stage prod, then Finish prod staging. Visitors were moved to 0.2.27, back to 0.2.26 across its migration, and forward to 0.2.27 again, each with no interruption.

## What happened

| Time (UTC) | Event |
|---|---|
| 04:18 | Load test on QA (0.2.26): p95 2,019 ms, database CPU 100%. Same as case study 0012 |
| 04:30–04:50 | Query Store read through Azure's Query Performance Insight API, which needs no firewall change. The list queries only appeared after Query Store's next write to disk, about 15 minutes later |
| | The owner asked whether this was the best fix, and whether admins, who might see every tenant, would stay slow. They don't: every signed-in user, admin included, has one organization. But the question exposed two weaknesses in the first proposal, below |
| 11:00–11:45 | Named filters built; SQL-shape unit tests added; local SQL Server benchmark and isolation check (evidence) |
| 11:47 | Pushed `6dfa4d2`; CI, CodeQL and the dev deploy passed; migration applied on dev |
| 12:04 | Promoted to QA; QA's tests passed (Bruno, Playwright, ZAP) |
| 12:20 | Load test on QA (0.2.27): p95 1,852 ms, 35% more requests |
| 12:59 | **Stage prod**: gate passed, approved by the owner. Migration on prod's database, which needed a second try (below). 0.2.27 started with no visitors, 14/14 smoke tests at its own address |
| 13:14 | Finish prod staging, first try: the GitHub mobile app couldn't load the approval screen, so the owner cancelled it. Nothing had run, so nothing changed |
| 13:27 | **Switch to the staged version**, approved: 1m43s. Recorded as a `staged promotion`; GitHub Release v0.2.27 published and marked Latest |
| 13:47 | **Switch back** to 0.2.26, approved: 2m29s. 0.2.26 ran against 0.2.27's indexes; 14/14 smoke tests. v0.2.26 became Latest again, with a new row |
| 14:00 | **Switch back** to 0.2.27, approved: 2m20s. Prod ends on 0.2.27. Grafana's five alert rules stayed quiet throughout |

## Finding 1: "no tenant or this organization" kept every list query from using its indexes

Every one of the five costliest queries contained:

```sql
(@ef_filter__p2 = CAST(1 AS bit) OR [c].[OrganizationId] = @ef_filter__TenantId)
```

That is EF Core's translation of `TenantId == null || c.OrganizationId == TenantId`. SQL Server caches one plan per query text, and that plan has to be right whether the parameter says "no tenant" or not. So it can't seek on `OrganizationId`, and every index starting with it is unusable. The cost wasn't reading more rows: there is only one organization, so it matches every row anyway. The cost was **order**. An index on (organization, updated) already holds the contracts newest first, so the first page is the first 20 entries. Without it, all 5,000 rows are read and sorted for every page.

Measured locally on the same data: default list 72 → 4 ms, status Active 62 → 3 ms, 100 by counterparty 77 → 6 ms. Two sorts still had no index at all: by end date (an index on organization, *status*, end date can't give end-date order) and by value. Indexes for both took them from 74 → 13 ms and 55 → 4 ms. They were added only once the benchmark showed they help.

## Finding 2: the filter failed open

The first proposal kept the same meaning: a separate cached model for "no tenant". The owner's question led to comparing alternatives, and the comparison showed the old filter's other flaw. With no tenant, it showed **every** organization's contracts. Today there is one organization and every request that reads contracts is signed in, so nothing leaked. But it's the wrong default for the day a second organization exists.

EF Core 10's named filters fix both problems. `Tenant` is always `OrganizationId = tenant`, and with no tenant it matches nothing. `SoftDelete` hides deleted contracts. The only system path that reads contracts, the daily job, now asks for every organization by name (`IgnoreQueryFilters([QueryFilters.Tenant])`). It keeps the soft-delete filter, where before it switched both filters off and repeated the soft-delete condition itself.

Tested two ways:
- **Unit tests** check the generated SQL in three cases: a tenant gives a plain filter, no tenant matches nothing, and ignoring the tenant filter keeps soft delete.
- **On a real database,** with a second organization added by hand: a signed-in admin couldn't find or open its contract, and anonymous requests got 401. The daily job still expired its overdue contract.

## Finding 3: the load test can't show the gain as lower times

LT-01 has 50 users with no pause, so it always runs the database at 100%. Time saved on one request is spent on more requests: 17,099 instead of 12,701 in the same five minutes (+35%). Even a cheap first page still waits about 500 ms in the queue, behind the text searches. These read every contract in the organization, because "contains" can't use an ordinary index. Locally, they are now three quarters of the remaining CPU. Full-text search is already a Phase 2 item in the spec (§1.2). The owner decided the improvement is enough for a demo and closed the search work. The miss remains in LT-01's results, as it has since case study 0012.

## Finding 4: prod's database was asleep when the migration ran

The migration's first try failed with error 40613 ("not currently available"). Prod's serverless database was resuming from auto-pause. The deploy's retry, 30 seconds later, applied it (OPS-06). That is what the retry is for, so nothing changed.

## The release paths this exercised

| Path | First time on prod with | Result |
|---|---|---|
| Stage prod → switch to the staged version | A different build (every earlier test re-deployed 0.2.26) | Recorded as `staged promotion`, with the reason from Stage prod's gate, which Finish prod staging read from the run that staged it |
| Automatic GitHub Release after a deployment | A real deployment | v0.2.27 published with its 8 commits since 0.2.26, marked Latest |
| Switch back across a migration | A schema change | 0.2.26 ran against 0.2.27's indexes, which only add things (DB-03); smoke tests passed |
| Release after a switch back | An older version | v0.2.26 marked Latest again, with the switch back as a new row; then v0.2.27 again |

`release-history.sh prod` now shows the kinds: `staged promotion`, `switch back`, `switch back`.

## What this demonstrates

- **Measure, then fix.** Query Store named the cause, which the first load test could only point towards. The fix was compared with alternatives before it was built. Each index was added only after a benchmark showed it helped. The QA load test gave the honest result: a real gain, and a target still missed.
- **Performance work can find security bugs.** The same filter that slowed every list query also failed open. The fix turns the default round: a missing tenant now sees nothing.
- **A release path that is tested before it is needed.** The manual path, the automatic release notes, and switching back across a migration all ran on prod with a real build. Visitors were moved three times without noticing.

## Gaps and follow-ups

- **LT-01 still fails** (p95 1,852 ms against 300 ms). The owner accepted this for a demo. Full-text search (spec §1.2) or a load test with realistic pauses would be the next steps.
- **No test of the filter against SQL Server in CI.** The isolation check ran on a local database. CI only checks the generated SQL.
- **A rollback, recorded with its kind, isn't tested on prod.** It uses the same steps as a promotion.
- **The GitHub mobile app** couldn't load an approval screen. Approving from the phone's browser worked.
- **A wrong commit message reached the release notes.** `41fe534` was pushed with the previous commit's message, and the v0.2.27 notes list it that way. The correction is in `6dfa4d2`'s message, the line above it.
