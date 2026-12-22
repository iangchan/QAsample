# Case study 0012: the first load test found the database's limit

> **Date:** 2026-12-20 · **Status:** open. The cause is found; nothing is fixed yet. The contract list misses its speed target under load because QA's database runs out of processor, not because of the app
> **Evidence:** [load test, run 50669520023](https://github.com/iangchan/QAsample/actions/runs/50669520023) ([log excerpt](evidence/0012/load-test-50669520023.log)) · [Azure metrics for both runs](evidence/0012/qa-azure-metrics.txt) · [warm-up and ramp-up timings from the first run](evidence/0012/local-run-warm-up-and-ramp-up.txt)

## Summary

The JMeter load tests ([LT-01 and LT-02](../specification.md)) ran against QA for the first time on 2026-12-20: once from my machine, then from the new GitHub Actions workflow. Both runs gave the same answer.

- **Simultaneous creates (LT-02) passed.** 90 contracts created by 30 authors at the same moment, all succeeded, no reference number repeated.
- **The contract list (LT-01) failed.** With 50 users, 95% of requests finished within 1,941 ms and 1,926 ms (the p95), against a target of 300 ms ([NFR-01](../specification.md)). Not one request failed: the app was slow, not broken.

The JMeter numbers alone say *that* it was slow, not *why*. Azure's metrics for the same minutes answered that: **the database was at 100% processor for the whole test, while the app used about 0.2 of its 0.5 CPU.** The JMeter results show the same thing from the outside: the system handled about **45 requests a second** whether 5 users or 50 were sending them. More users only meant a longer queue.

The load tests only report; they aren't part of the prod gate (DEP-03), so this didn't block a release. It's recorded here as a finding to act on, with what the evidence does and doesn't show yet.

## The setup

| | QA |
|---|---|
| Build | 0.2.21 (`6427764`) |
| App | Azure Container Apps, 0.5 CPU and 1 GiB, one copy |
| Database | Azure SQL serverless, free offer: up to 2 vCores, pausing when idle |
| Data | 5,000 contracts (the `large-dataset` seed), owned by three accounts, in five statuses |
| Load | 50 users with **no pause** between requests, ramping up over 60 seconds, then 5 minutes at full load. Each request is one of ten list searches, picked at random |

No pause means each user sends its next request the moment the last one answers, so there are always 50 requests in progress. That was a deliberate choice, to make the test as heavy as 50 users can make it. Real people stop to read, so 50 of them would send far fewer requests than this (see [What the result means](#what-the-result-means)).

Prod uses the same database size (2 vCores; only its behaviour when the free allowance runs out differs), so what QA shows here applies to prod too.

## What happened

| When (UTC) | Event |
|---|---|
| 17:58 | **First run, from my machine.** A smoke check (one sign-in, one create) and a 1-minute warm-up with 5 users pass |
| 17:59–18:05 | Contract list: p95 1,941 ms, 0 errors. Creates pass. Azure's metrics, checked afterwards, show the database at 100% processor |
| 19:28 | **Second run, from GitHub Actions** ([run 50669520023](https://github.com/iangchan/QAsample/actions/runs/50669520023)). Smoke check and warm-up pass |
| 19:29–19:36 | Contract list: p95 1,926 ms, 0 errors. Creates pass. Database at 100% again |

Two runs from two different places, an hour and a half apart, came within 15 ms of each other. The result is the system's, not a fluke of the network or of where the test ran from.

## Finding the bottleneck

### 1. The system had a ceiling of about 45 requests a second

The JMeter log prints a summary every 30 seconds. Put the warm-up next to the full test:

| | Users | Requests a second | Average time |
|---|---|---|---|
| Warm-up | 5 | 44.4 | 112 ms |
| Contract list, full load | 50 | 44.5 | 1,089–1,155 ms |

Ten times the users, the same number of requests a second, ten times the wait. That's what a queue looks like: the system finishes about 45 requests a second no matter how many are waiting, so each request's time is roughly *users ÷ requests a second* (50 ÷ 45 ≈ 1.1 s, 5 ÷ 45 ≈ 0.11 s).

The ramp-up from the first run shows where the ceiling was reached ([timings](evidence/0012/local-run-warm-up-and-ramp-up.txt)):

| Seconds in | Users | Requests a second | Median | p95 |
|---|---|---|---|---|
| 0–10 | up to 9 | 34 | 120 ms | 283 ms |
| 10–20 | up to 18 | 45 | 268 ms | 543 ms |
| 20–30 | up to 26 | 44 | 444 ms | 933 ms |
| 40–50 | up to 44 | 45 | 798 ms | 1,557 ms |
| 60 onward | 50 | 42–46 | about 1,100 ms | about 1,950 ms |

By about 10 users the ceiling was reached (in the GitHub run's warm-up, 5 users already made 44 a second), and from then on adding users added only waiting. At 5 users, the target was met: the warm-up's p95 was 200 ms.

### 2. The database was the part that was full

Azure's per-minute metrics for both runs ([table](evidence/0012/qa-azure-metrics.txt)):

| During full load | First run | GitHub run |
|---|---|---|
| Database processor | 99.8–100% | 95–100% |
| Database reads from disk | 4–7% | 0% |
| App processor | 0.20–0.21 of 0.5 | 0.20–0.23 of 0.5 |
| App memory | about 310 MB of 1 GiB | about 300 MB of 1 GiB |

- **The database's processor was full;** the app's wasn't. The app spent most of its time waiting for answers.
- **It isn't the disk.** In the GitHub run the database read nothing from disk: all 5,000 contracts fit in memory. The work is the processor checking and sorting rows.
- **Errors stayed at zero** because the app and database queue requests rather than refuse them. Nothing timed out (JMeter waits up to 30 seconds).

### 3. Which searches cost the most

Every search was slower under load, because they all queue for the same processor. But the order is telling:

| Search | Warm-up median, first run (5 users) | Full-load p95, GitHub run (50 users) |
|---|---|---|
| Text search (`q=contract 012`) | 152 ms | 2,204 ms |
| Reference-number prefix (`q=CTR-2026-01`) | 151 ms | 2,152 ms |
| 100 per page, by counterparty | 124 ms | 1,617 ms |
| Page 150, by end date | 118 ms | 1,493 ms |
| Counterparty contains (`granite`) | 124 ms | 1,472 ms |
| First page | 172 ms | 1,362 ms |
| Status Active | 101 ms | 1,028 ms |
| Value range, highest first | 102 ms | 1,003 ms |
| Expiring soon | 92 ms | 796 ms |
| Two statuses and a type | 90 ms | 794 ms |

Reading the query code (`ContractRepository.SearchAsync`) explains most of the order. This is from reading the code, not yet from the database's own records:

- **Every search runs two queries:** one to count all the matches (for "page 3 of 200"), then one to fetch the page.
- **The text search can't use an index.** `q` matches a reference number *starting with* the text, or a title or counterparty *containing* it. "Containing" means checking the text of every row, in both queries.
- **The reference-number search is just as slow** because it goes through the same `q` search. A reference number alone could use the unique index on reference numbers, but combined with the "containing" checks, the database still reads every row.
- **"Counterparty contains"** has an index on counterparty, but "contains" can't use it either.
- **The fastest searches filter by status first,** which has an index (organisation, status, end date), so the database looks at fewer rows.

## What the result means

- **The requirement isn't met as written.** NFR-01 asks for a p95 under 300 ms at 50 users, and the test as designed (50 users, no pauses) gets 1.9 s. In these runs the p95 was about 1.75 times the average, so a p95 of 300 ms means an average of about 0.17 s. With 50 requests always in progress, that's about 300 requests a second: around six times today's 45.
- **It doesn't mean 50 real people would wait 2 seconds.** A real user who pauses even 10 seconds between searches sends about one request every 10 seconds. 50 of them would send about 5 a second, around a ninth of what QA handled. The test measures the ceiling, and the ceiling is about 45 list requests a second.
- **The app isn't the limit.** Adding app CPU or copies would change nothing while the database is full.
- **The free database is the limit,** and the expensive searches use most of it. Prod has the same database size.
- **Report-only was the right call.** Had LT-01 been part of the prod gate, every release since would be blocked by a limit no code change in those releases caused or could fix. The load tests report; a person decides.

## What this demonstrates

- **A load test gives a number, not a reason.** The cause needed a second source: the platform's own metrics for the same minutes.
- **Flat throughput with rising wait times means a queue.** The next question is always which resource is full, and here the answer was clear: database processor at 100%, app at 40%.
- **Results were checked across runs.** Two runs from different places agreed within 1%.
- **Test design shapes the meaning of a result.** No pauses is a stress test. The same 50 users with realistic pauses would be a different, easier test, and both are worth having.
- **The failure was cheap to find.** A free-tier database, 5,000 rows and a 9-minute run found the system's limit before any real user did.

## Gaps and follow-ups

- **Measure before changing anything.** Azure SQL's Query Store records which queries used the most processor. That would confirm (or correct) the reading of the code above before any query or index changes. *Done 2026-12-22: Query Store found the tenant filter kept every list query from using its indexes; fixed in 0.2.27, see [case study 0014](0014-tenant-filter-and-a-staged-release.md).*
- **Possible fixes, to weigh after measuring:**
  - Send a search that looks like a reference number (`CTR-…`) to the reference-number index only, instead of also checking every title and counterparty.
  - Full-text search for titles and counterparties, instead of "contains" on every row.
  - Count the matches less often, or more cheaply, than once per page.
  - A larger database. This leaves the free offer and costs money every month, so it's the last option for a demo, not the first.
- **Add a realistic test next to the stress test.** 50 users with pauses between requests (for example 5 to 15 seconds) would answer "do 50 people get a fast list?" while LT-01 keeps measuring the ceiling.
- **Not tested: the web pages.** The load test calls the API. The web UI's contract list runs the same query, so it should hit the same limit, but that's not measured.
- **Not tested: other parts of the app under load.** Only the list and creates are tested. Contract details, the dashboard and approvals have no load tests yet.
