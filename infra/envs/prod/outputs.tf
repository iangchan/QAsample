output "app_url" {
  description = "Public URL of the Container App."
  value       = module.environment.app_url
}

output "resource_group_name" {
  value = module.environment.resource_group_name
}

output "key_vault_name" {
  description = "Holds the generated secrets (JWT signing key, seed password, test-hooks key)."
  value       = module.environment.key_vault_name
}

output "sql_server_fqdn" {
  value = module.environment.sql_server_fqdn
}

output "sql_database_name" {
  value = module.environment.sql_database_name
}

output "app_identity_name" {
  description = "Use in CREATE USER [<name>] FROM EXTERNAL PROVIDER, run as the SQL admin."
  value       = module.environment.app_identity_name
}

output "deploy_identity_name" {
  description = "Use in the one-time SQL script (infra/sql), as the migration identity."
  value       = module.environment.deploy_identity_name
}

output "github_environment_variables" {
  description = "Values for the GitHub Environment's variables. Identifiers only, not secrets."
  value       = module.environment.github_environment_variables
}

output "app_identity_client_id" {
  value = module.environment.app_identity_client_id
}

output "scheduled_job_names" {
  description = "The scheduled jobs. Start one by hand with: az containerapp job start -g <resource group> -n <name>"
  value       = module.environment.scheduled_job_names
}

output "maintenance_identity_name" {
  description = "The demo reset's database identity. Use in infra/sql/grant-maintenance-identity.sql, run as the SQL admin."
  value       = module.environment.maintenance_identity_name
}
