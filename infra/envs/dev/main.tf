# Dev: deployed automatically after CI passes on main (spec 10.1, ADR 0016). Everything an
# environment needs is in infra/modules/environment; this file holds what's particular to dev.
module "environment" {
  source = "../../modules/environment"

  environment         = "dev"
  sql_admin_object_id = var.sql_admin_object_id

  # The Staging profile, like QA: deployed but not prod (see the variable's description).
  aspnetcore_environment = "Staging"
  test_hooks_enabled     = true

  # Rotated once (2026-12-12).
  secret_versions = { seed_password = 2 }

  # OPS-04: send metrics to Grafana Cloud (ADR 0023). The token is grafana-metrics-token in
  # dev's Key Vault, stored by hand (README, "Metrics").
  metrics = {
    endpoint    = "https://otlp-gateway-prod-ca-east-0.grafana.net/otlp"
    instance_id = "1973266"
  }
}

# ------------------------------------------------------------------------------------------
# Dev's resources were created at the top level, before the module existed. These blocks tell
# Terraform they moved into the module, so it moves them in state instead of destroying and
# recreating them. They can be deleted once every state that had the old addresses has been
# applied (dev is the only one).
# ------------------------------------------------------------------------------------------

moved {
  from = random_string.suffix
  to   = module.environment.random_string.suffix
}
moved {
  from = azurerm_resource_group.main
  to   = module.environment.azurerm_resource_group.main
}
moved {
  from = azurerm_log_analytics_workspace.main
  to   = module.environment.azurerm_log_analytics_workspace.main
}
moved {
  from = azurerm_container_app_environment.main
  to   = module.environment.azurerm_container_app_environment.main
}
moved {
  from = azurerm_user_assigned_identity.app
  to   = module.environment.azurerm_user_assigned_identity.app
}
moved {
  from = azurerm_key_vault.main
  to   = module.environment.azurerm_key_vault.main
}
moved {
  from = azurerm_role_assignment.kv_terraform_writer
  to   = module.environment.azurerm_role_assignment.kv_terraform_writer
}
moved {
  from = azurerm_role_assignment.kv_app_reader
  to   = module.environment.azurerm_role_assignment.kv_app_reader
}
moved {
  from = azurerm_key_vault_secret.jwt_signing_key
  to   = module.environment.azurerm_key_vault_secret.jwt_signing_key
}
moved {
  from = azurerm_key_vault_secret.test_hooks_key
  to   = module.environment.azurerm_key_vault_secret.test_hooks_key[0]
}
moved {
  from = azurerm_key_vault_secret.seed_password
  to   = module.environment.azurerm_key_vault_secret.seed_password
}
moved {
  from = azurerm_mssql_server.main
  to   = module.environment.azurerm_mssql_server.main
}
moved {
  from = azurerm_mssql_firewall_rule.allow_azure_services
  to   = module.environment.azurerm_mssql_firewall_rule.allow_azure_services
}
moved {
  from = azapi_resource.database
  to   = module.environment.azapi_resource.database
}
moved {
  from = azurerm_container_app.main
  to   = module.environment.azurerm_container_app.main
}
moved {
  from = azurerm_user_assigned_identity.deploy
  to   = module.environment.azurerm_user_assigned_identity.deploy
}
moved {
  from = azurerm_federated_identity_credential.github_environment
  to   = module.environment.azurerm_federated_identity_credential.github_environment
}
moved {
  from = azurerm_role_assignment.deploy_container_app
  to   = module.environment.azurerm_role_assignment.deploy_container_app
}
moved {
  from = azurerm_role_assignment.deploy_assign_app_identity
  to   = module.environment.azurerm_role_assignment.deploy_assign_app_identity
}
moved {
  from = azurerm_role_assignment.deploy_sql_firewall
  to   = module.environment.azurerm_role_assignment.deploy_sql_firewall
}
moved {
  from = azurerm_role_assignment.deploy_reader
  to   = module.environment.azurerm_role_assignment.deploy_reader
}
