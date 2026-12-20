output "app_url" {
  description = "Public URL of the Container App."
  value       = "https://${azurerm_container_app.main.ingress[0].fqdn}"
}

output "resource_group_name" {
  value = azurerm_resource_group.main.name
}

output "key_vault_name" {
  description = "Holds the generated secrets (JWT signing key, seed password, test-hooks key)."
  value       = azurerm_key_vault.main.name
}

output "sql_server_fqdn" {
  value = azurerm_mssql_server.main.fully_qualified_domain_name
}

output "sql_database_name" {
  value = azapi_resource.database.name
}

output "app_identity_name" {
  description = "Use in CREATE USER [<name>] FROM EXTERNAL PROVIDER, run as the SQL admin."
  value       = azurerm_user_assigned_identity.app.name
}

output "deploy_identity_name" {
  description = "Use in the one-time SQL script (infra/sql), as the migration identity."
  value       = azurerm_user_assigned_identity.deploy.name
}

output "github_environment_variables" {
  description = "Values for the GitHub Environment's variables. Identifiers only, not secrets."
  value = {
    AZURE_CLIENT_ID       = azurerm_user_assigned_identity.deploy.client_id
    AZURE_TENANT_ID       = data.azurerm_client_config.current.tenant_id
    AZURE_SUBSCRIPTION_ID = data.azurerm_client_config.current.subscription_id
    AZURE_RESOURCE_GROUP  = azurerm_resource_group.main.name
    CONTAINER_APP_NAME    = azurerm_container_app.main.name
    SQL_SERVER_NAME       = azurerm_mssql_server.main.name
    SQL_DATABASE_NAME     = azapi_resource.database.name
  }
}

output "maintenance_identity_name" {
  description = "The demo reset's database identity (prod only). Use in infra/sql/grant-maintenance-identity.sql, run as the SQL admin."
  value       = one(azurerm_user_assigned_identity.maintenance[*].name)
}

output "scheduled_job_names" {
  description = "The scheduled jobs (prod only). Start one by hand with: az containerapp job start -g <resource group> -n <name>"
  value       = { for key, job in azurerm_container_app_job.scheduled : key => job.name }
}

output "app_identity_client_id" {
  value = azurerm_user_assigned_identity.app.client_id
}
