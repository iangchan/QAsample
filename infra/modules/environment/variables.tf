variable "environment" {
  type        = string
  description = "Environment name, used in resource names and tags."

  validation {
    condition     = contains(["dev", "qa", "prod"], var.environment)
    error_message = "Environment must be dev, qa or prod."
  }
}

variable "location" {
  type        = string
  description = "Azure region for every resource."
  default     = "centralus"
}

variable "github_oidc_subject_prefix" {
  type        = string
  description = <<-EOT
    Start of the "sub" claim in GitHub's OIDC tokens for the repository whose deploy workflows
    may sign in to this environment. GitHub's immutable form includes the owner and repository
    IDs, so a deleted and recreated repository of the same name can't reuse the trust. Read it with:
      gh api repos/<owner>/<repo>/actions/oidc/customization/sub --jq .sub_claim_prefix
  EOT
  default     = "repo:iangchan@253379696/QAsample@1473967979"
}

variable "sql_admin_object_id" {
  type        = string
  description = "Entra object ID of the SQL server's admin (a person or group). Not taken from the signed-in identity, so a pipeline run can't replace the admin."
}

variable "free_limit_exhaustion_behavior" {
  type        = string
  description = "What the free SQL database does when its monthly free allowance is used up: AutoPause (stop until next month) or BillOverUsage (keep running, pay for the extra)."
  default     = "BillOverUsage"

  validation {
    condition     = contains(["AutoPause", "BillOverUsage"], var.free_limit_exhaustion_behavior)
    error_message = "Must be AutoPause or BillOverUsage."
  }
}

variable "aspnetcore_environment" {
  type        = string
  description = <<-EOT
    ASPNETCORE_ENVIRONMENT for the app: a behaviour profile, not the environment's name (that is
    var.environment). ASP.NET's three names are used as profiles:
      - Development: a developer's own machine only. No HSTS (browsers would cache it for all
        of localhost) and the developer exception page, with stack traces. Never deployed.
      - Staging: any deployed environment that isn't prod (dev, QA). HSTS, the generic error
        page, and test hooks and Swagger allowed (TH-01, spec 10.1).
      - Production: prod. As Staging, but test hooks and Swagger can't register.
  EOT

  validation {
    condition     = contains(["Staging", "Production"], var.aspnetcore_environment)
    error_message = "Must be Staging or Production. Development is for local machines only: it turns off HSTS and shows stack traces."
  }
}

variable "test_hooks_enabled" {
  type        = bool
  description = "Register the /api/test/* hooks (dev and QA only, spec 10.3). When false, the hooks' key isn't created at all."
}

variable "secret_versions" {
  type        = map(number)
  description = <<-EOT
    Write-only version of each generated secret. A secret's value is only written when its
    version changes: to rotate one, increase its number and apply.
  EOT
  default     = {}
}

variable "min_replicas" {
  type        = number
  description = <<-EOT
    Copies of the app kept running when idle (spec 10.1). 0 scales to zero: free while idle,
    but the first request after a quiet spell waits for the app to start. 1 keeps one warm,
    which is billed around the clock beyond the free monthly allowance.
  EOT
  default     = 0

  validation {
    condition     = contains([0, 1], var.min_replicas)
    error_message = "Must be 0 or 1 (max_replicas is 1)."
  }
}

variable "key_vault_purge_protection" {
  type        = bool
  description = <<-EOT
    Keep a deleted Key Vault (and its secrets) for the retention period, unpurgeable. Safer for
    a real production system, but it can never be turned off again, and the vault's name can't
    be reused until the period ends.
  EOT
  default     = false
}

variable "demo_enabled" {
  type        = bool
  description = <<-EOT
    Make this the public demo site (spec 10.4): the sign-in page lists one demo account per role
    with the shared seed password (DM-01), and a weekly job restores the demo data (DM-03).
    Prod only: dev and QA keep their seed password private and reset data in their test runs.
  EOT
  default     = false
}

variable "daily_job_enabled" {
  type        = bool
  description = <<-EOT
    Run the daily contract job (JOB-03) on a schedule. Prod only: dev and QA run it through the
    test hook, when their tests need it.
  EOT
  default     = false
}

variable "metrics" {
  type = object({
    endpoint    = string
    instance_id = string
  })
  description = <<-EOT
    Where the app sends its metrics (OPS-04, ADR 0023): the Grafana Cloud stack's OTLP endpoint
    and instance id, from the OpenTelemetry tile in the Grafana Cloud portal. Neither is secret.
    The app signs in with a token that may only write metrics. It's stored by hand in this
    environment's Key Vault as `grafana-metrics-token` (see the README), never in Terraform, and
    must be there before this is set, or the new revision can't start. Null: no metrics are sent.
  EOT
  default     = null
}

variable "budget" {
  type = object({
    amount     = number # per calendar month, in the billing account's currency (CAD)
    start_date = string # first day of a month, e.g. "2026-12-01"; Azure refuses an earlier month
  })
  description = <<-EOT
    A monthly cost budget on this environment's resource group (OPS-08). Azure emails the
    subscription's Owners when actual spending reaches 50%, 80% and 100% of the amount, and when
    the month's forecast passes 100%. Owners rather than addresses, so no email is kept in the
    repo. A budget only warns: it never stops anything. Null: no budget.
  EOT
  default     = null
}
