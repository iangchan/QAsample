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
- A person runs `plan` and `apply` with their own Azure sign-in. CI only checks the code: `terraform fmt` and `terraform validate` on every change (CI-09), which need no Azure credentials. Scheduled drift detection can be added later.
- GitHub Actions logs in to Azure with OIDC federated credentials, so no long-lived client secret is stored anywhere. Those credentials are scoped to deploying the app (its Container App, the SQL server for the migration firewall rule, read access to the resource group) and can't reach the Terraform state.

**Updated 2026-12-15:** this ADR first planned for pull requests to run `terraform plan` and merges to `main` to run `apply`. That was dropped before it was built. All changes go straight to `main` from a single author, so there's no pull request to show a plan on, and the infrastructure changes rarely. A CI plan would also need credentials that can read the state and every resource, a path into prod that a repo meant to go public shouldn't have. Checking format and validity catches broken Terraform without any of that.
