# 0009. Control time and test data through an injectable clock and test hooks

- **Status:** Accepted
- **Date:** 2026-11-26
- **Related:** ARCH-02, §10.3, TH-01 to TH-04, JOB-01, DM-03

## Context

Many rules depend on dates: contract activation, auto-renewal, expiry, and the "expiring soon" notices sent 30 days ahead. Testing those against a deployed environment means either waiting real days or reaching around the app to edit the database. Automated suites also need a known starting dataset before every run.

## Decision

- All "current time" comes from an `IClock` interface. No code calls `DateTime.UtcNow` directly (ARCH-02).
- In dev and QA only, `/api/test/*` endpoints:
  - reset the data to a baseline
  - load named scenarios
  - set or advance the clock
  - run the daily job on demand
- The clock offset is stored in the database, so every replica agrees on "now" (TH-04).
- Three locks keep the hooks out of production:
  - they're registered only when the environment isn't `Production` **and** `TestHooks__Enabled=true` (TH-01)
  - every call needs an `X-Test-Key` header (TH-03)
  - a prod smoke test asserts every hook route returns 404 (TH-02)

## Consequences

- Date-dependent rules can be tested end to end in seconds. For example: create a contract, advance 40 days, run the daily job, check that it expired.
- Each test run starts from known data, which reduces flaky tests.
- The hooks are a deliberate backdoor in non-production environments, so the three locks above are themselves tested.
- Prod uses a separate nightly demo-data reset (DM-03), which is part of the product, not a test hook.
