# ------------------------------------------------------------------------------------------
# Scheduled jobs (spec JOB-03, DM-03, ADR 0021)
#
# Azure Container Apps Jobs that run the app's own image in job mode (`--job <name>`): the
# same build as the web app, which the deploy points them at after each verified deploy. They
# use the app's identity, secrets and registry credentials, so they need nothing new.
#
# Prod only. Dev and QA run the daily job through the test hook, on the tests' schedule, and
# reset their data in every test run, so a scheduled job there would only get in the way.
# ------------------------------------------------------------------------------------------

locals {
  scheduled_jobs = merge(
    var.daily_job_enabled ? {
      daily = {
        name = "caj-${local.workload}-daily-${local.env}"
        # JOB-03: every day at 06:00 UTC. The job is idempotent per date (JOB-02).
        cron  = "0 6 * * *"
        retry = 1
      }
    } : {},
    var.demo_enabled ? {
      demo-reset = {
        name = "caj-${local.workload}-reset-${local.env}"
        # DM-03: Mondays at 05:00 UTC (Sunday evening in North America), an hour before the
        # daily job, which then runs against the fresh baseline.
        cron  = "0 5 * * 1"
        retry = 1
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
    identity_ids = [azurerm_user_assigned_identity.app.id]
  }

  secret {
    name                = "jwt-signing-key"
    key_vault_secret_id = azurerm_key_vault_secret.jwt_signing_key.versionless_id
    identity            = azurerm_user_assigned_identity.app.id
  }
  secret {
    name                = "seed-password"
    key_vault_secret_id = azurerm_key_vault_secret.seed_password.versionless_id
    identity            = azurerm_user_assigned_identity.app.id
  }
  secret {
    name                = "ghcr-pull-token"
    key_vault_secret_id = azurerm_key_vault_secret.ghcr_pull_token.versionless_id
    identity            = azurerm_user_assigned_identity.app.id
  }

  registry {
    server               = "ghcr.io"
    username             = var.ghcr_username
    password_secret_name = "ghcr-pull-token" # remove once the repo and image are public
  }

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
        value = "Server=tcp:${azurerm_mssql_server.main.fully_qualified_domain_name},1433;Database=${local.sql_database_name};Authentication=Active Directory Managed Identity;User Id=${azurerm_user_assigned_identity.app.client_id};Encrypt=True"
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
}

# Lets the deploy point each job at the new image, scoped to that job alone. Updating a job
# re-sends its identity settings, which deploy_assign_app_identity (deploy.tf) already allows.
resource "azurerm_role_assignment" "deploy_scheduled_job" {
  for_each = azurerm_container_app_job.scheduled

  scope                = each.value.id
  role_definition_name = "Container Apps Jobs Contributor"
  principal_id         = azurerm_user_assigned_identity.deploy.principal_id
}
