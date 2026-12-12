# 0018. Write the UI end-to-end tests in Playwright TypeScript

- **Status:** Accepted
- **Date:** 2026-12-11
- **Related:** §2 (test layers), NFR-04, DEP-03, [0011](0011-test-tooling.md) (replaces its UI end-to-end choice), [0016](0016-separate-promotion-workflows.md)

## Context

[ADR 0011](0011-test-tooling.md) chose Playwright for .NET (C#) for the UI tests, because C# matches the app and Azure-focused roles. Before any UI test was written, the portfolio's target was settled as **general SDET roles**, not .NET employers only. That changes the balance:

- In SDET job postings, "Playwright" mostly means the TypeScript version.
- Playwright is built TypeScript-first. Its own test runner, `@playwright/test`, includes fixtures, parallel runs, retries, sharding, an HTML report and UI mode. Playwright for .NET is a library on top of NUnit, MSTest or xUnit, so several of those features are missing or have to be assembled.
- Documentation, examples and community answers are TypeScript first.

## Options considered

1. **Keep Playwright for .NET (C#).** One language across the repo, and the existing NuGet audit and pinning cover it. A thinner tool, and a weaker signal for general SDET roles.
2. **Playwright TypeScript.** The full test runner and the most widely used form of Playwright. Adds a Node.js toolchain to the repo.
3. **Playwright Python.** Also well supported, but less common for Playwright in job postings than TypeScript, and it adds a toolchain just the same.

## Decision

Write the UI end-to-end tests in **TypeScript with `@playwright/test`**, as an npm project in `tests/ContractDemo.E2E/` (named like `tests/ContractDemo.UnitTests/`; first written as `tests/e2e/`). Accessibility checks use `@axe-core/playwright`. Everything else in ADR 0011 stands.

## Consequences

- The best Playwright tooling: the HTML report and traces on failure for CI, and UI mode for writing and debugging tests locally.
- A second toolchain in the repo. It gets the same supply-chain care as .NET: a committed `package-lock.json`, `npm ci` in CI, exact versions, `npm audit` in CI and Dependabot for the npm ecosystem.
- Test code can't reuse the app's C# constants (statuses, role names). UI tests mostly work from what the page shows, so the cost is small.
- TypeScript is a new language for the author, though close to C# (same designer, similar classes, generics and `async`/`await`). Learning it is part of what the portfolio shows.
- The results still feed the prod gate (DEP-03): CI publishes them in JUnit format alongside the HTML report.
