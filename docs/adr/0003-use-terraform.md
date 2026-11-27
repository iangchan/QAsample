# 0003. Manage infrastructure with Terraform

- **Status:** Accepted
- **Date:** 2026-11-24
- **Related:** [0001](0001-host-on-azure-container-apps.md), [0005](0005-use-github-hosted-runners.md)

## Context

All Azure resources (resource groups, Container Apps, Azure SQL, Key Vault, managed identities) must be created from code, so environments are reproducible and can be torn down and rebuilt.

## Options considered

1. **Bicep.** Azure-native and has no state file, but it only works with Azure.
2. **Pulumi.** Infrastructure in a general-purpose language, but it's less common in job postings.
3. **Terraform.** The most widely used IaC tool across clouds, with a mature Azure provider.

## Decision

Use Terraform, with remote state in an Azure Storage Account and one module set reused by dev, QA and prod through different variables.

## Consequences

- The skill transfers to AWS and GCP roles.
- The state file has to be protected. It lives in a Storage Account with locking, never in the repo.
- Pull requests run `terraform plan`, and merges to `main` run `apply`. Scheduled drift detection can be added later.
- GitHub Actions logs in to Azure with OIDC federated credentials, so no long-lived client secret is stored anywhere.
