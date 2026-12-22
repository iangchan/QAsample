# Architecture decision records

Why ContractDemo is built the way it is. Each record captures one decision: its context, the options considered, and the trade-offs accepted. See [0000](0000-record-architecture-decisions.md) for how the log works, and [template.md](template.md) to add a new record.

| # | Decision | Status | Date |
|---|---|---|---|
| [0000](0000-record-architecture-decisions.md) | Record architecture decisions | Accepted | 2026-11-27 |
| [0001](0001-host-on-azure-container-apps.md) | Host on Azure Container Apps | Accepted | 2026-11-24 |
| [0002](0002-use-azure-sql-free-offer.md) | Use Azure SQL (free offer) in Azure and SQL Server 2022 locally | Accepted | 2026-11-24 |
| [0003](0003-use-terraform.md) | Manage infrastructure with Terraform | Accepted | 2026-11-24 |
| [0004](0004-promote-one-image-digest.md) | Build once and promote one image digest through dev, QA and prod | Accepted (mechanism replaced by [0016](0016-separate-promotion-workflows.md)) | 2026-11-24 |
| [0005](0005-use-github-hosted-runners.md) | Use GitHub-hosted runners only | Accepted | 2026-11-24 |
| [0006](0006-use-ghcr.md) | Use GitHub Container Registry for images | Accepted | 2026-11-24 |
| [0007](0007-aspnet-core-mvc-layered.md) | Build a layered ASP.NET Core 10 app with an MVC UI and REST API | Accepted | 2026-11-26 |
| [0008](0008-no-admin-api.md) | Keep admin functions out of the REST API | Accepted | 2026-11-26 |
| [0009](0009-injectable-clock-and-test-hooks.md) | Control time and test data through an injectable clock and test hooks | Accepted | 2026-11-26 |
| [0010](0010-configuration-from-environment.md) | Configure the app from the environment and Key Vault only | Accepted | 2026-11-26 |
| [0011](0011-test-tooling.md) | Choose a tool for each test layer | Accepted (UI tool replaced by [0018](0018-playwright-typescript.md); integration layer dropped by [0022](0022-no-integration-test-layer.md)) | 2026-11-26 |
| [0012](0012-prometheus-and-grafana-cloud.md) | Expose Prometheus metrics and use Grafana Cloud for dashboards | Accepted (the `/metrics` page replaced by [0023](0023-push-metrics-to-grafana-cloud.md)) | 2026-11-24 |
| [0013](0013-chiseled-runtime-image.md) | Use a chiseled, non-root runtime image pinned by digest | Accepted (distribution replaced by [0017](0017-azure-linux-distroless-runtime.md)) | 2026-11-27 |
| [0014](0014-ai-at-development-time-only.md) | Use AI at development time only | Accepted | 2026-11-24 |
| [0015](0015-pin-ci-dependencies.md) | Pin CI actions to commit SHAs and run Trivy from its pinned image | Accepted | 2026-11-27 |
| [0016](0016-separate-promotion-workflows.md) | Deploy with three separate workflows: dev on merge, QA and prod by manual promotion | Accepted | 2026-12-11 |
| [0017](0017-azure-linux-distroless-runtime.md) | Use the Azure Linux 3.0 distroless runtime image | Accepted | 2026-12-11 |
| [0018](0018-playwright-typescript.md) | Write the UI end-to-end tests in Playwright TypeScript | Accepted | 2026-12-11 |
| [0019](0019-record-deployments-in-environment-files.md) | Record each deployment in a committed environment file that the E2E tests read | Accepted | 2026-12-12 |
| [0020](0020-content-addressed-images.md) | Decide whether to build an image by whether one exists for the app's content | Accepted | 2026-12-17 |
| [0021](0021-scheduled-jobs-run-the-app-image.md) | Run prod's scheduled jobs from the app's own image, in job mode | Accepted | 2026-12-17 |
| [0022](0022-no-integration-test-layer.md) | Don't build a separate integration-test layer for now | Accepted | 2026-12-19 |
| [0023](0023-push-metrics-to-grafana-cloud.md) | Push metrics to Grafana Cloud with OpenTelemetry | Accepted | 2026-12-21 |
| [0024](0024-alerts-and-uptime-check-in-grafana.md) | Alert from Grafana Cloud, check uptime from outside, and keep both in Terraform | Accepted | 2026-12-21 |
| [0025](0025-blue-green-deploys.md) | Deploy blue/green with Container Apps revisions; in prod, promote and switch automatically, or stage and switch by hand | Accepted | 2026-12-21 |
| [0026](0026-published-test-reports.md) | Publish one Allure report of QA's test runs, with history, on GitHub Pages | Accepted | 2026-12-22 |

**The Azure region** got no ADR of its own: every environment runs in Central US (`centralus`, the default in [the shared Terraform module](../../infra/modules/environment/variables.tf)), a North American region that offers both Container Apps and the Azure SQL free offer.
