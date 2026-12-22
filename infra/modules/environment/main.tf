data "azurerm_client_config" "current" {}

resource "random_string" "suffix" {
  length  = 4
  upper   = false # many Azure names must be lowercase
  special = false # storage accounts and Key Vaults allow only letters, digits (and hyphens for Key Vault)
  numeric = true
}

# ------------------------------------------------------------------------------------------
# Resource group
# ------------------------------------------------------------------------------------------

resource "azurerm_resource_group" "main" {
  name     = local.resource_group_name
  location = var.location
  tags     = local.tags
}

# ------------------------------------------------------------------------------------------
# Logging and the Container Apps environment
# ------------------------------------------------------------------------------------------

resource "azurerm_log_analytics_workspace" "main" {
  name                = local.log_analytics_name
  location            = azurerm_resource_group.main.location
  resource_group_name = azurerm_resource_group.main.name
  sku                 = "PerGB2018"
  retention_in_days   = 30
  daily_quota_gb      = 0.5 # hard cap on log ingestion, the main cost risk
  tags                = local.tags
}

resource "azurerm_container_app_environment" "main" {
  name                       = local.container_env_name
  location                   = azurerm_resource_group.main.location
  resource_group_name        = azurerm_resource_group.main.name
  logs_destination           = "log-analytics" # required in azurerm 5.x to link the workspace
  log_analytics_workspace_id = azurerm_log_analytics_workspace.main.id
  tags                       = local.tags

  # Azure now creates every environment with workload profiles, including a free
  # "Consumption" profile (pay per use, scale to zero). Declared here so the code matches
  # what Azure creates; without it, every plan tries to remove the profile.
  workload_profile {
    name                  = "Consumption"
    workload_profile_type = "Consumption" # min/max counts aren't allowed for Consumption
  }
}

# ------------------------------------------------------------------------------------------
# App identity and Key Vault
# ------------------------------------------------------------------------------------------

# The app's own identity: signs in to Key Vault and SQL without any password.
resource "azurerm_user_assigned_identity" "app" {
  name                = local.app_identity_name
  location            = azurerm_resource_group.main.location
  resource_group_name = azurerm_resource_group.main.name
  tags                = local.tags
}

resource "azurerm_key_vault" "main" {
  name                       = local.key_vault_name
  location                   = azurerm_resource_group.main.location
  resource_group_name        = azurerm_resource_group.main.name
  tenant_id                  = data.azurerm_client_config.current.tenant_id
  sku_name                   = "standard"
  rbac_authorization_enabled = true # required in azurerm 5.x; access is by Azure role, not access policy
  soft_delete_retention_days = 7
  purge_protection_enabled   = var.key_vault_purge_protection
  tags                       = local.tags
}

# Whoever runs Terraform must be able to write the generated secrets into the vault.
resource "azurerm_role_assignment" "kv_terraform_writer" {
  scope                = azurerm_key_vault.main.id
  role_definition_name = "Key Vault Secrets Officer"
  principal_id         = data.azurerm_client_config.current.object_id
}

# The app may only read secrets.
resource "azurerm_role_assignment" "kv_app_reader" {
  scope                = azurerm_key_vault.main.id
  role_definition_name = "Key Vault Secrets User"
  principal_id         = azurerm_user_assigned_identity.app.principal_id
}

# Generated secrets. No secret value appears in these files OR in Terraform state:
# - "ephemeral" passwords exist only in memory while Terraform runs, and are never saved
# - value_wo ("write-only") sends the value to Key Vault without recording it in state
# The value is only written when value_wo_version changes. To rotate a secret, increase
# its version number and apply. Key Vault keeps the old versions.
ephemeral "random_password" "jwt_signing_key" {
  length  = 64
  special = false
}

ephemeral "random_password" "test_hooks_key" {
  count   = var.test_hooks_enabled ? 1 : 0
  length  = 40
  special = false
}

ephemeral "random_password" "seed_password" {
  length      = 20
  min_upper   = 1
  min_lower   = 1
  min_numeric = 1
  min_special = 1 # ASP.NET Identity rules: 12+ characters, mixed character types
}

resource "azurerm_key_vault_secret" "jwt_signing_key" {
  name             = "jwt-signing-key"
  value_wo         = ephemeral.random_password.jwt_signing_key.result
  value_wo_version = local.secret_versions.jwt_signing_key
  key_vault_id     = azurerm_key_vault.main.id
  depends_on       = [azurerm_role_assignment.kv_terraform_writer]
}

# Only where test hooks exist (dev and QA). Prod has no hooks, so no key for them either.
resource "azurerm_key_vault_secret" "test_hooks_key" {
  count            = var.test_hooks_enabled ? 1 : 0
  name             = "test-hooks-key"
  value_wo         = ephemeral.random_password.test_hooks_key[0].result
  value_wo_version = local.secret_versions.test_hooks_key
  key_vault_id     = azurerm_key_vault.main.id
  depends_on       = [azurerm_role_assignment.kv_terraform_writer]
}

resource "azurerm_key_vault_secret" "seed_password" {
  name             = "seed-password"
  value_wo         = ephemeral.random_password.seed_password.result
  value_wo_version = local.secret_versions.seed_password
  key_vault_id     = azurerm_key_vault.main.id
  depends_on       = [azurerm_role_assignment.kv_terraform_writer]
}

# ------------------------------------------------------------------------------------------
# SQL
# ------------------------------------------------------------------------------------------

resource "azurerm_mssql_server" "main" {
  name                = local.sql_server_name
  resource_group_name = azurerm_resource_group.main.name
  location            = azurerm_resource_group.main.location
  version             = "12.0"
  minimum_tls_version = "1.2"
  tags                = local.tags

  azuread_administrator {
    login_username              = "contractdemo-sql-admin" # a display label; object_id is what counts
    object_id                   = var.sql_admin_object_id
    azuread_authentication_only = true # no SQL logins or passwords exist (DB-05, NFR-06)
  }
}

# Allows network traffic from Azure services, including the Container App. Entra-only
# authentication still rejects anyone without an authorised identity. Private networking
# (VNet + private endpoint) is the planned upgrade.
resource "azurerm_mssql_firewall_rule" "allow_azure_services" {
  name             = "AllowAzureServices"
  server_id        = azurerm_mssql_server.main.id
  start_ip_address = "0.0.0.0"
  end_ip_address   = "0.0.0.0"
}

# Creates this environment's database on the server above (parent_id). azurerm 5.16 has no
# arguments for the SQL free offer, so azapi sets the Azure properties directly. These are
# the settings Azure requires for a free-offer database: serverless General Purpose, 2 vCores
# max, 32 GB (the free allowance).
resource "azapi_resource" "database" {
  type      = "Microsoft.Sql/servers/databases@2025-01-01"
  name      = local.sql_database_name
  parent_id = azurerm_mssql_server.main.id
  location  = azurerm_resource_group.main.location
  tags      = local.tags

  body = {
    sku = {
      # General Purpose serverless. Azure stores the name without the vCore count, which goes
      # in capacity instead ("GP_S_Gen5_2" in the portal = GP_S_Gen5 + capacity 2).
      name     = "GP_S_Gen5"
      tier     = "GeneralPurpose"
      family   = "Gen5"
      capacity = 2
    }
    properties = {
      useFreeLimit                     = true
      freeLimitExhaustionBehavior      = var.free_limit_exhaustion_behavior
      autoPauseDelay                   = 60                             # minutes idle before pausing
      minCapacity                      = 0.5                            # vCores when running
      maxSizeBytes                     = 34359738368                    # 32 GB, the free allowance
      collation                        = "SQL_Latin1_General_CP1_CI_AS" # DB-07
      requestedBackupStorageRedundancy = "Local"
      zoneRedundant                    = false
    }
  }
}

# ------------------------------------------------------------------------------------------
# The app
# ------------------------------------------------------------------------------------------

resource "azurerm_container_app" "main" {
  name                         = local.container_app_name
  container_app_environment_id = azurerm_container_app_environment.main.id
  resource_group_name          = azurerm_resource_group.main.name
  # Multiple: blue/green (DEP-12, ADR 0025). Each deploy starts the new revision next to the one
  # serving visitors, with no traffic, checks it at its own address, then moves the traffic.
  revision_mode = "Multiple"
  # Keep the last 10 turned-off revisions: switch back (DEP-06) turns the previous one on again.
  # Unset, Azure reported 0 and deleted turned-off revisions by itself (case study 0013).
  # Turned-off revisions cost nothing.
  max_inactive_revisions = 10
  workload_profile_name  = "Consumption" # the environment's pay-per-use profile
  tags                   = local.tags

  identity {
    type         = "UserAssigned"
    identity_ids = [azurerm_user_assigned_identity.app.id]
  }

  # Container App secrets are references to Key Vault, read with the app's identity.
  # Only names and vault addresses are here, never values.
  secret {
    name                = "jwt-signing-key"
    key_vault_secret_id = azurerm_key_vault_secret.jwt_signing_key.versionless_id
    identity            = azurerm_user_assigned_identity.app.id
  }
  dynamic "secret" {
    for_each = azurerm_key_vault_secret.test_hooks_key
    content {
      name                = "test-hooks-key"
      key_vault_secret_id = secret.value.versionless_id
      identity            = azurerm_user_assigned_identity.app.id
    }
  }
  secret {
    name                = "seed-password"
    key_vault_secret_id = azurerm_key_vault_secret.seed_password.versionless_id
    identity            = azurerm_user_assigned_identity.app.id
  }
  # The Grafana Cloud token isn't generated here: Grafana makes it, and it's stored in the vault
  # by hand (var.metrics). This refers to it by name, latest version.
  dynamic "secret" {
    for_each = var.metrics == null ? [] : [var.metrics]
    content {
      name                = "grafana-metrics-token"
      key_vault_secret_id = "${azurerm_key_vault.main.vault_uri}secrets/grafana-metrics-token"
      identity            = azurerm_user_assigned_identity.app.id
    }
  }
  # No registry block: the image on GHCR is public, so Azure pulls it anonymously (ADR 0006).
  # Don't add credentials "just in case": GHCR refuses a pull with bad credentials even for a
  # public image (case study 0011).

  ingress {
    external_enabled = true
    target_port      = 8080
    # Only what Terraform creates the app with: from then on the deploy workflow sets traffic by
    # revision name (see lifecycle below), since in Multiple mode "latest revision" would send
    # visitors to a new revision before it has been checked.
    traffic_weight {
      latest_revision = true
      percentage      = 100
    }
  }

  template {
    min_replicas = var.min_replicas
    max_replicas = 1

    container {
      name   = "contractdemo"
      image  = local.placeholder_image # replaced by the deploy job, see lifecycle below
      cpu    = 0.5
      memory = "1Gi" # Consumption plan: CPU and memory must be an allowed pair

      env {
        name  = "ASPNETCORE_ENVIRONMENT"
        value = var.aspnetcore_environment # anything but Production lets test hooks register (TH-01)
      }
      env {
        name  = "App__EnvironmentName"
        value = var.environment
      }
      env {
        name = "ConnectionStrings__Sql"
        # No password: the app signs in to SQL as its managed identity.
        value = "Server=tcp:${azurerm_mssql_server.main.fully_qualified_domain_name},1433;Database=${local.sql_database_name};Authentication=Active Directory Managed Identity;User Id=${azurerm_user_assigned_identity.app.client_id};Encrypt=True"
      }
      env {
        name        = "Jwt__SigningKey"
        secret_name = "jwt-signing-key"
      }
      env {
        name  = "TestHooks__Enabled"
        value = tostring(var.test_hooks_enabled)
      }
      dynamic "env" {
        for_each = azurerm_key_vault_secret.test_hooks_key
        content {
          name        = "TestHooks__Key"
          secret_name = "test-hooks-key"
        }
      }
      env {
        name        = "Seed__Password"
        secret_name = "seed-password"
      }
      env {
        name  = "Demo__Enabled"
        value = tostring(var.demo_enabled) # DM-01: list the demo accounts on the sign-in page
      }
      env {
        name  = "Database__MigrateOnStartup"
        value = "false" # the pipeline applies migrations (ARCH-04)
      }
      # OPS-04: send metrics to Grafana Cloud once a minute, where set up.
      dynamic "env" {
        for_each = var.metrics == null ? [] : [var.metrics]
        content {
          name  = "Metrics__Endpoint"
          value = env.value.endpoint
        }
      }
      dynamic "env" {
        for_each = var.metrics == null ? [] : [var.metrics]
        content {
          name  = "Metrics__InstanceId"
          value = env.value.instance_id
        }
      }
      dynamic "env" {
        for_each = var.metrics == null ? [] : [var.metrics]
        content {
          name        = "Metrics__Token"
          secret_name = "grafana-metrics-token"
        }
      }

      # TCP probes ("is something listening on 8080?") rather than HTTP ones on /health/*:
      # - they pass for the placeholder image too, which has no /health endpoints
      # - an HTTP readiness probe on /health/ready would take the app out of service while
      #   the free-tier database resumes from auto-pause (OPS-06), even though the app
      #   itself is fine and its pages can say "starting up"
      # /health/live and /health/ready (OPS-01, OPS-02) stay for the pipeline's
      # post-deploy check and for monitoring.
      liveness_probe {
        transport = "TCP"
        port      = 8080
      }
      readiness_probe {
        transport = "TCP"
        port      = 8080
      }
    }
  }

  lifecycle {
    # Terraform creates the app with the placeholder image, then the CI deploy job owns the
    # image: it deploys each new image by digest. Without this, every terraform apply would
    # roll the app back to the placeholder. Traffic is the deploy's too (DEP-12): Terraform
    # resetting it would move visitors to whichever revision is newest, checked or not.
    ignore_changes = [template[0].container[0].image, ingress[0].traffic_weight]

    # Prod must never run with test hooks (spec 10.1, TH-01): refuse the plan rather than rely
    # on the app's own check alone.
    precondition {
      condition     = var.environment != "prod" || (var.aspnetcore_environment == "Production" && !var.test_hooks_enabled)
      error_message = "Prod must run as ASPNETCORE_ENVIRONMENT=Production, with test hooks off."
    }

    # The demo site publishes its seed password (DM-01). Where test hooks are on, that password
    # is the test suite's, and the tests wipe the data on every run: never make such an
    # environment the public demo.
    precondition {
      condition     = !(var.demo_enabled && var.test_hooks_enabled)
      error_message = "demo_enabled and test_hooks_enabled can't both be on: the demo site's password is public."
    }
  }

  # The app can only read Key Vault secrets once its role assignment exists.
  depends_on = [azurerm_role_assignment.kv_app_reader]
}
