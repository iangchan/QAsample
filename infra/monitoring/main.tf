# OPS-09: alerts, an uptime check from outside Azure, and the dashboard, in Grafana Cloud
# (ADR 0024). Applied by hand like the environments (ADR 0003). The first apply is in two steps,
# because Grafana's tokens live in a vault this folder creates (README, "Alerts").

data "azurerm_client_config" "current" {}

# ------------------------------------------------------------------------------------------
# A vault for Grafana's tokens, apart from the environments' vaults: the app can read every
# secret in its own environment's vault, and these tokens can change Grafana.
# ------------------------------------------------------------------------------------------

resource "random_string" "suffix" {
  length  = 4
  upper   = false
  special = false
}

resource "azurerm_resource_group" "monitoring" {
  name     = "rg-contractdemo-monitoring"
  location = "centralus"
  tags     = local.tags
}

resource "azurerm_key_vault" "tokens" {
  name                       = "kvcontractdemomon${random_string.suffix.result}"
  location                   = azurerm_resource_group.monitoring.location
  resource_group_name        = azurerm_resource_group.monitoring.name
  tenant_id                  = data.azurerm_client_config.current.tenant_id
  sku_name                   = "standard"
  rbac_authorization_enabled = true
  soft_delete_retention_days = 7
  tags                       = local.tags
}

# Only whoever runs Terraform (you) can store and read the tokens.
resource "azurerm_role_assignment" "tokens_officer" {
  scope                = azurerm_key_vault.tokens.id
  role_definition_name = "Key Vault Secrets Officer"
  principal_id         = data.azurerm_client_config.current.object_id
}

# ------------------------------------------------------------------------------------------
# Grafana
# ------------------------------------------------------------------------------------------

# Alerts are emailed to the address stored as alert-email in the token vault (README, "Alerts"):
# not a secret, but kept out of the public repo. It's in Terraform's state, which is private.
data "azurerm_key_vault_secret" "alert_email" {
  name         = "alert-email"
  key_vault_id = azurerm_key_vault.tokens.id
}

resource "grafana_contact_point" "email" {
  name = "contractdemo-email"

  email {
    addresses    = [data.azurerm_key_vault_secret.alert_email.value]
    single_email = true
  }
}

data "grafana_data_source" "metrics" {
  name = var.metrics_data_source
}

resource "grafana_folder" "contractdemo" {
  uid   = "contractdemo"
  title = "ContractDemo"
}

# The dashboard, from the file in the repo. Edits made in Grafana are replaced on the next apply.
resource "grafana_dashboard" "contractdemo" {
  folder      = grafana_folder.contractdemo.uid
  config_json = file("${path.module}/../../monitoring/grafana/contractdemo-dashboard.json")
  overwrite   = true # takes over the copy imported by hand (same uid)
}

# The uptime check: Grafana's probes load prod's liveness page every 2 minutes. /health/live
# doesn't touch the database, so the checks never keep it awake (OPS-06).
data "grafana_synthetic_monitoring_probes" "all" {}

resource "grafana_synthetic_monitoring_check" "prod_live" {
  job       = "contractdemo-prod"
  target    = "${var.prod_url}/health/live"
  enabled   = true
  probes    = [for name in var.probes : data.grafana_synthetic_monitoring_probes.all.probes[name]]
  frequency = 120000 # milliseconds
  timeout   = 10000
  labels    = { environment = "prod" }

  settings {
    http {
      method          = "GET"
      fail_if_not_ssl = true
    }
  }
}

# The weekly report (OPS-10) goes to the same address, through its own contact point: one with
# no "resolved" email, since the report "resolves" every week when its quarter hour ends.
resource "grafana_contact_point" "report" {
  name = "contractdemo-report"

  email {
    addresses               = [data.azurerm_key_vault_secret.alert_email.value]
    single_email            = true
    disable_resolve_message = true
  }
}

# OPS-10: a rule used as a weekly report. Its trigger (T) is true only in the quarter hour before
# the Monday demo reset, so it "fires" once a week, and the email carries the week's numbers
# (locals.tf, report_queries).
resource "grafana_rule_group" "reports" {
  name             = "reports"
  folder_uid       = grafana_folder.contractdemo.uid
  interval_seconds = 60

  rule {
    name           = "Prod weekly report"
    condition      = "R"
    for            = "0s"
    no_data_state  = "OK" # the trigger returns nothing outside its quarter hour
    exec_err_state = "Error"
    labels         = { environment = "prod", severity = "info" }
    annotations = {
      summary     = "Prod's week: visitors and what they did, before Monday's demo reset."
      description = local.report_description
    }

    notification_settings {
      contact_point   = grafana_contact_point.report.name
      repeat_interval = "1d" # once: it stops "firing" at 05:00
    }

    data {
      ref_id         = "T"
      datasource_uid = data.grafana_data_source.metrics.uid
      relative_time_range {
        from = 600
        to   = 0
      }
      model = jsonencode({
        refId         = "T"
        expr          = local.report_trigger
        instant       = true
        range         = false
        intervalMs    = 60000
        maxDataPoints = 43200
      })
    }

    dynamic "data" {
      for_each = local.report_queries
      iterator = query
      content {
        ref_id         = query.key
        datasource_uid = data.grafana_data_source.metrics.uid
        relative_time_range {
          from = 8 * 86400 # a week, plus the day before it for the first day's visitors
          to   = 0
        }
        model = jsonencode({
          refId         = query.key
          expr          = query.value
          instant       = true
          range         = false
          intervalMs    = 60000
          maxDataPoints = 43200
        })
      }
    }

    data {
      ref_id         = "R"
      datasource_uid = "__expr__"
      relative_time_range {
        from = 0
        to   = 0
      }
      model = jsonencode({
        refId      = "R"
        type       = "threshold"
        expression = "T"
        datasource = { type = "__expr__", uid = "__expr__" }
        conditions = [{ evaluator = { type = "gt", params = [0] } }]
      })
    }
  }
}

# The alert rules. Each runs a query on the metrics every minute, and fires when its result
# passes the threshold for the "for" time. Alerts are emailed, and again when resolved.
resource "grafana_rule_group" "prod" {
  name             = "prod"
  folder_uid       = grafana_folder.contractdemo.uid
  interval_seconds = 60

  dynamic "rule" {
    for_each = local.prod_rules
    content {
      name           = rule.value.name
      condition      = "B"
      for            = rule.value.for
      no_data_state  = rule.value.no_data
      exec_err_state = "Error"
      labels         = { environment = "prod", severity = rule.value.severity }
      annotations = {
        summary     = rule.value.summary
        description = rule.value.description
      }

      notification_settings {
        contact_point   = grafana_contact_point.email.name
        repeat_interval = "4h" # remind every 4 hours while it's still firing
      }

      data {
        ref_id         = "A"
        datasource_uid = data.grafana_data_source.metrics.uid
        relative_time_range {
          from = rule.value.range_seconds
          to   = 0
        }
        model = jsonencode({
          refId         = "A"
          expr          = rule.value.query
          instant       = true
          range         = false
          intervalMs    = 60000
          maxDataPoints = 43200
        })
      }

      data {
        ref_id         = "B"
        datasource_uid = "__expr__"
        relative_time_range {
          from = 0
          to   = 0
        }
        model = jsonencode({
          refId      = "B"
          type       = "threshold"
          expression = "A"
          datasource = { type = "__expr__", uid = "__expr__" }
          conditions = [{ evaluator = { type = rule.value.op, params = [rule.value.threshold] } }]
        })
      }
    }
  }
}
