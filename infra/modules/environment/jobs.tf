# ------------------------------------------------------------------------------------------
# Scheduled jobs (spec JOB-03, DM-03, ADR 0021)
#
# Azure Container Apps Jobs that run the app's own image in job mode (`--job <name>`): the
# same build as the web app, which the deploy points them at after each verified deploy. They
# use the same secrets as the app, and pull the public image the same way, with no credentials.
#
# The daily job signs in as the app's identity: it changes data the way the app does. The demo
# reset signs in as a separate maintenance identity, the only one allowed to delete audit
# entries in prod (AU-03, DB-05): the web app, which visitors use, keeps DENY UPDATE, DELETE on
# the audit table, so nothing reachable from a request can erase audit history.
#
# Prod only. Dev and QA run the daily job through the test hook, on the tests' schedule, and
# reset their data in every test run, so a scheduled job there would only get in the way.
# ------------------------------------------------------------------------------------------

# The demo reset's database identity (DB-05). Needs a one-time SQL grant: infra/sql/grant-maintenance-identity.sql.
resource "azurerm_user_assigned_identity" "maintenance" {
  count = var.demo_enabled ? 1 : 0

  name                = local.maintenance_identity_name
  location            = azurerm_resource_group.main.location
  resource_group_name = azurerm_resource_group.main.name
  tags                = local.tags
}

# Reads the same secrets as the app (the seed password, the JWT key the app's startup checks
# for, and the GHCR pull token), and nothing else.
resource "azurerm_role_assignment" "kv_maintenance_reader" {
  count = var.demo_enabled ? 1 : 0

  scope                = azurerm_key_vault.main.id
  role_definition_name = "Key Vault Secrets User"
  principal_id         = azurerm_user_assigned_identity.maintenance[0].principal_id
}

# Updating the reset job re-sends its identity settings, which Azure only accepts from someone
# allowed to assign that identity (as deploy_assign_app_identity does for the app's).
resource "azurerm_role_assignment" "deploy_assign_maintenance_identity" {
  count = var.demo_enabled ? 1 : 0

  scope                = azurerm_user_assigned_identity.maintenance[0].id
  role_definition_name = "Managed Identity Operator"
  principal_id         = azurerm_user_assigned_identity.deploy.principal_id
}

locals {
  app_identity = {
    id        = azurerm_user_assigned_identity.app.id
    client_id = azurerm_user_assigned_identity.app.client_id
  }
  maintenance_identity = {
    id        = one(azurerm_user_assigned_identity.maintenance[*].id)
    client_id = one(azurerm_user_assigned_identity.maintenance[*].client_id)
  }

  # DM-03: Mondays at 05:00 UTC (Sunday evening in North America), an hour before the daily job,
  # which then runs against the fresh baseline. The app's warning banner before it (DM-04) uses
  # the same time from its own defaults (DemoOptions); a unit test fails if the two disagree.
  demo_reset = {
    cron_day = 1 # Monday (cron's day of the week: 0 is Sunday)
    hour_utc = 5
  }

  scheduled_jobs = merge(
    var.daily_job_enabled ? {
      daily = {
        name = "caj-${local.workload}-daily-${local.env}"
        # JOB-03: every day at 06:00 UTC. The job is idempotent per date (JOB-02).
        cron     = "0 6 * * *"
        retry    = 1
        identity = local.app_identity
      }
    } : {},
    var.demo_enabled ? {
      demo-reset = {
        name     = "caj-${local.workload}-reset-${local.env}"
        cron     = "0 ${local.demo_reset.hour_utc} * * ${local.demo_reset.cron_day}" # DM-03
        retry    = 1
        identity = local.maintenance_identity
      }
    } : {},
  )
}

resource "azurerm_container_app_job" "scheduled" {
  for_each = local.scheduled_jobs

  name                         = each.value.name
  location                     = azurerm_resource_group.main.location
  resource_group_name          = azurerm_resource_group.main.name
  container_app_environment_id = azurerm_container_app_environment.main.id
  workload_profile_name        = "Consumption"
  tags                         = local.tags

  # A run that hangs is stopped after 30 minutes. Until the first deploy replaces the
  # placeholder image, which serves web pages and never exits, a scheduled run ends that way.
  replica_timeout_in_seconds = 1800
  replica_retry_limit        = each.value.retry

  schedule_trigger_config {
    cron_expression          = each.value.cron
    parallelism              = 1
    replica_completion_count = 1
  }

  identity {
    type         = "UserAssigned"
    identity_ids = [each.value.identity.id]
  }

  secret {
    name                = "jwt-signing-key"
    key_vault_secret_id = azurerm_key_vault_secret.jwt_signing_key.versionless_id
    identity            = each.value.identity.id
  }
  secret {
    name                = "seed-password"
    key_vault_secret_id = azurerm_key_vault_secret.seed_password.versionless_id
    identity            = each.value.identity.id
  }
  # No registry block: the image is public (ADR 0006), as for the app in main.tf.

  template {
    container {
      name   = "contractdemo"
      image  = local.placeholder_image # replaced by the deploy job, see lifecycle below
      args   = ["--job", each.key]
      cpu    = 0.5
      memory = "1Gi"

      env {
        name  = "ASPNETCORE_ENVIRONMENT"
        value = var.aspnetcore_environment
      }
      env {
        name  = "App__EnvironmentName"
        value = var.environment
      }
      env {
        name  = "ConnectionStrings__Sql"
        value = "Server=tcp:${azurerm_mssql_server.main.fully_qualified_domain_name},1433;Database=${local.sql_database_name};Authentication=Active Directory Managed Identity;User Id=${each.value.identity.client_id};Encrypt=True"
      }
      env {
        name        = "Jwt__SigningKey"
        secret_name = "jwt-signing-key"
      }
      env {
        name  = "TestHooks__Enabled"
        value = "false"
      }
      env {
        name        = "Seed__Password"
        secret_name = "seed-password"
      }
      env {
        name  = "Demo__Enabled"
        value = tostring(var.demo_enabled)
      }
      env {
        name  = "Database__MigrateOnStartup"
        value = "false" # the pipeline applies migrations (ARCH-04)
      }
    }
  }

  lifecycle {
    # As for the app: the deploy owns the image (DEP-04 step 3).
    ignore_changes = [template[0].container[0].image]
  }

  # A job reads its Key Vault secrets when it's created, so its identity's role must exist first.
  depends_on = [azurerm_role_assignment.kv_app_reader, azurerm_role_assignment.kv_maintenance_reader]
}

# Lets the deploy point each job at the new image, scoped to that job alone. Updating a job
# re-sends its identity settings, which deploy_assign_app_identity (deploy.tf) and
# deploy_assign_maintenance_identity (above) allow.
resource "azurerm_role_assignment" "deploy_scheduled_job" {
  for_each = azurerm_container_app_job.scheduled

  scope                = each.value.id
  role_definition_name = "Container Apps Jobs Contributor"
  principal_id         = azurerm_user_assigned_identity.deploy.principal_id
}
