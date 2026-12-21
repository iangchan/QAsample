# 0024. Alert from Grafana Cloud, check uptime from outside, and keep both in Terraform

- **Status:** Accepted
- **Date:** 2026-12-21
- **Related:** OPS-08, OPS-09, [0023](0023-push-metrics-to-grafana-cloud.md), [0012](0012-prometheus-and-grafana-cloud.md), [0003](0003-use-terraform.md)

## Context

Prod sends its metrics to Grafana Cloud ([ADR 0023](0023-push-metrics-to-grafana-cloud.md)), but nobody is told when something goes wrong: a visitor would notice an outage before the owner did. Three questions need answers: is the site up, is it working well, and what is it costing.

A dead app can't report its own death, so "is it up" has to be asked from outside. Prod runs all the time and sends its numbers every minute whether or not anyone visits, so silence from it is never normal. Dev and QA sleep when idle, so neither silence nor anything else from them is worth an email.

## Options considered

1. **Azure Monitor alerts and Application Insights availability tests.** Native to Azure, but each alert rule and test is billed, and most would repeat what the metrics already show.
2. **Grafana Cloud alerting and Synthetic Monitoring, set up by hand.** Free within the tier's limits (100,000 test executions a month), next to the metrics the rules read. Nothing records what was set up, or why.
3. **The same, managed by Terraform (the `grafana` provider).** As option 2, but reviewable and rebuildable like the rest of the infrastructure. Terraform needs two Grafana tokens.

For cost, Azure's own budgets are free and are the only thing that sees the bill.

## Decision

Option 3, in its own Terraform folder (`infra/monitoring/`, applied by hand like the environments), plus an Azure budget on prod's resource group in the environment module (OPS-08):

- **Uptime:** Grafana's Montreal and Ohio probes load prod's `/health/live` every 2 minutes, about 43,000 executions a month. Not `/health/ready`, which would wake the database every 2 minutes and use up its free allowance (ADR 0002).
- **Alert rules (prod only):** down (most probes failing for 4 minutes), silent (no metrics for 10 minutes), any server error, slow (p95 over 2 s for 10 minutes with real traffic), and sign-in guessing (over 10 failures on unknown names in 15 minutes). Emailed when they fire and when they resolve.
- **The dashboard** moves into Terraform from the file in the repo, so it's no longer imported by hand.
- **Secrets:** Grafana's tokens (one for alerts and dashboards, one for Synthetic Monitoring) live in a Key Vault of this folder's own, not an environment's: the app can read every secret in its own environment's vault, and these tokens can change Grafana. Terraform reads them as ephemeral values, so they're never written to its state or plans. The alert email address is kept there too: not a secret, but not for the public repo.

## Consequences

- The owner hears about an outage, an error or a slow spell within minutes, and about cost before the month ends.
- The first apply takes two steps, because the tokens must be stored in a vault the same configuration creates.
- Changes made in Grafana's UI to these alerts or the dashboard are overwritten by the next apply: they're made in the repo.
- The rules know the app's metric names. Renaming a metric means changing the rule, or it goes quiet (the "silent" rule watches a .NET runtime metric, which the app doesn't name).
- The "slow" rule ignores quiet periods, so one slow request (the database waking) doesn't email anyone. A slow site with almost no visitors goes unreported.
- The email contact point uses the provider's `grafana_contact_point`, which works but is deprecated: Grafana plans to remove its API in Grafana 14. Move it to `grafana_apps_notifications_receiver_v1beta1` before then.
- Rules on dev and QA, and alerts on the scheduled jobs, are left out until they'd be useful.
