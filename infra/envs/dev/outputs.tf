output "app_url" {
  description = "Public URL of the Container App."
  value       = "https://${azurerm_container_app.main.ingress[0].fqdn}"
}

output "resource_group_name" {
  value = azurerm_resource_group.main.name
}

output "key_vault_name" {
  description = "Add the ghcr-pull-token secret to this vault by hand."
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

output "app_identity_client_id" {
  value = azurerm_user_assigned_identity.app.client_id
}
