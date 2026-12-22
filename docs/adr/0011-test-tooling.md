# 0011. Choose a tool for each test layer

- **Status:** Accepted. The UI end-to-end choice is replaced by [0018](0018-playwright-typescript.md): Playwright TypeScript instead of Playwright for .NET. The integration layer was never built, and [0022](0022-no-integration-test-layer.md) drops it.
- **Date:** 2026-11-26 (unit test runner confirmed 2026-11-27)
- **Related:** §2 (test layers), §11 (NFRs)

## Context

Testing is the focus of this portfolio. Each test layer needs a tool that suits it, is common in SDET job postings, and runs headless in CI with machine-readable results.

## Decision

| Layer | Tool | Why |
|---|---|---|
| Unit | **xUnit v3** on Microsoft Testing Platform | The current xUnit, and the runner .NET 10 supports. Tests are tagged with requirement IDs. |
| Integration | **xUnit v3 + Testcontainers** | Runs the API in-process against a real SQL Server container on every pull request. |
| API functional | **Bruno CLI** | Collections are plain-text files versioned with the code, with no cloud account needed (unlike Postman). It can import the OpenAPI description, and it outputs JUnit results. |
| UI end-to-end | **Playwright for .NET (C#)** | Modern, fast and reliable, with traces on failure and runs across Chromium, Firefox and WebKit. C# matches the app and Azure-focused roles. |
| Load | **Apache JMeter** | The most widely recognised load-testing tool in job postings. It runs in non-GUI mode in CI and produces an HTML dashboard. |
| Security | **OWASP ZAP** baseline scan, **Trivy** image scan, **CodeQL** | Standard free tools that cover running app, image and source code. |
| Accessibility | **axe-core** inside Playwright | Checks WCAG 2.2 AA on every screen the UI tests visit (NFR-04). |

## Options considered and rejected

- **NBomber** for load testing. It would keep the whole stack in C#, but it's far less recognised by employers than JMeter.
- **Postman/Newman** for API tests. Widely known, but collections are stored as JSON exports and Postman pushes towards a cloud workspace.
- **Playwright API testing** in place of Bruno. It would work, but a separate API tool shows the API layer being tested on its own terms.

## Consequences

- More tools to learn and wire into CI. That's intended: the breadth is part of what the portfolio demonstrates.
- Each tool's results are collected into one test report (my own reporting, built in Phase 5). Done with Allure Report for Bruno and Playwright: see [0026](0026-published-test-reports.md).
- The load-test thresholds come from NFR-01, and the load test run fails when they're missed. It only reports: it isn't part of the prod gate (spec DEP-03).
