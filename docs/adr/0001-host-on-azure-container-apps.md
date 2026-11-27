# 0001. Host on Azure Container Apps

- **Status:** Accepted
- **Date:** 2026-11-24
- **Related:** [0002](0002-use-azure-sql-free-offer.md), [0004](0004-promote-one-image-digest.md), §10.1

## Context

The app needs dev, QA and prod environments on Azure. I'm paying out of pocket, so monthly cost matters. The portfolio's focus is testing and delivery, so the hosting should be cheap and low-maintenance. Kubernetes is a useful keyword, but it isn't worth a large ongoing cost.

Estimated monthly cost (East US, pay-as-you-go, November 2026):

| Option | Approx. cost, running 24/7 |
|---|---|
| Two VMs (dev + QA on one, prod on the other) | ≈ $73 |
| AKS, one cluster with a namespace per environment | ≈ $55–75 |
| **Azure Container Apps**, scale to zero | **≈ $0–15** |

## Options considered

1. **Virtual machines running Docker Compose.** Shows Linux administration, but I'd own patching, TLS and backups. It's also the most expensive option.
2. **AKS.** Real Kubernetes, but the node, disk and load balancer cost money even when idle, and the cluster needs ongoing care.
3. **Azure Container Apps.** Managed containers with scale to zero, free managed TLS on `*.azurecontainerapps.io`, and revisions with traffic splitting.

## Decision

Use Azure Container Apps for all three environments, scaling to zero.

## Consequences

- The monthly free grant (180,000 vCPU-seconds, 360,000 GiB-seconds and 2 million requests per subscription) covers a low-traffic portfolio app.
- HTTPS works without owning a domain.
- Revisions make blue/green deploys and instant rollback in prod straightforward.
- **Cold starts:** a visitor to an idle app waits a few seconds (NFR-02). Prod can be kept warm later by setting `min_replicas = 1`, for roughly $5–15/month.
- There's less Linux administration to show. Kubernetes skills can still be shown at no Azure cost with a Helm chart deployed to a throwaway `kind` cluster in CI.
- Revisit if traffic grows past the free grant, or if a role I'm targeting specifically needs AKS experience.
