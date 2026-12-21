# OPS-08: a monthly cost budget on the environment's resource group. It covers everything in the
# group (app, database, Key Vault, logs), but not the Terraform state account, which has its own.
locals {
  budget_alerts = [
    { threshold = 50, type = "Actual" },
    { threshold = 80, type = "Actual" },
    { threshold = 100, type = "Actual" },
    { threshold = 100, type = "Forecasted" }, # the month is on course to go over
  ]
}

resource "azurerm_consumption_budget_resource_group" "main" {
  count = var.budget == null ? 0 : 1

  name              = "budget-${local.workload}-${local.env}"
  resource_group_id = azurerm_resource_group.main.id
  amount            = var.budget.amount
  time_grain        = "Monthly"

  time_period {
    start_date = "${var.budget.start_date}T00:00:00Z"
  }

  dynamic "notification" {
    for_each = local.budget_alerts
    content {
      enabled        = true
      threshold      = notification.value.threshold
      threshold_type = notification.value.type
      operator       = "GreaterThanOrEqualTo"
      contact_roles  = ["Owner"] # includes Owners of the subscription above
    }
  }
}
