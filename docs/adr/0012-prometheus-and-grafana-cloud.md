# 0012. Expose Prometheus metrics and use Grafana Cloud for dashboards

- **Status:** Accepted
- **Date:** 2026-11-24
- **Related:** OPS-04, OPS-05, [0001](0001-host-on-azure-container-apps.md)

## Context

The deployed environments need metrics, dashboards and alerts. The tools should be portable, not tied to one cloud, and cost nothing at this scale.

## Options considered

1. **Azure Monitor and Application Insights.** Built in, but Azure-specific, and costs grow with data volume.
2. **Self-hosted Prometheus and Grafana.** Fully open source, but on Container Apps they'd need persistent storage and always-on compute, which defeats scale-to-zero.
3. **App exposes Prometheus metrics, Grafana Cloud free tier stores and displays them.** Open-source formats with managed hosting.

## Decision

The app exposes a Prometheus `/metrics` endpoint, protected by a bearer token (OPS-04). Grafana Cloud's free tier collects the metrics and hosts the dashboards and alerts. Logs are structured JSON with a trace ID (OPS-05).

## Consequences

- Prometheus and Grafana are portable skills that work on any cloud or on Kubernetes.
- No monitoring infrastructure to run or pay for.
- Business metrics (contracts by status, approvals, failed sign-ins, job duration) sit alongside HTTP metrics, which makes for more interesting dashboards.
- Metrics are only collected while a replica is running. With scale-to-zero, gaps in the graphs are expected.
- Revisit if usage outgrows the free tier.

**Updated 2026-12-21:** the app pushes its metrics to Grafana Cloud instead of serving a `/metrics` page for Grafana Cloud to read. A page read every minute would be public and would keep the app, and with some metrics its database, awake. See [ADR 0023](0023-push-metrics-to-grafana-cloud.md). Grafana Cloud and the metrics themselves are as decided here.
