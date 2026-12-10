locals {
  workload = "contractdemo"
  env      = var.environment
  region   = var.location
  suffix   = random_string.suffix.result

  # Names follow Microsoft CAF: type-workload-environment-region, plus a random suffix
  # where Azure requires the name to be globally unique.
  resource_group_name = "rg-${local.workload}-${local.env}"
  log_analytics_name  = "log-${local.workload}-${local.env}-${local.region}"
  container_env_name  = "cae-${local.workload}-${local.env}-${local.region}"
  container_app_name  = "ca-${local.workload}-${local.env}"
  app_identity_name   = "id-${local.workload}-${local.env}-${local.region}"
  sql_server_name     = "sql-${local.workload}-${local.env}-${local.region}-${local.suffix}"
  sql_database_name   = "sqldb-${local.workload}-${local.env}"
  # Key Vault names are 3–24 characters. With hyphens, "prod" would make this 25, so no
  # delimiters here (CAF allows dropping them, as it does for storage accounts).
  key_vault_name = "kv${local.workload}${local.env}${local.suffix}"

  tags = {
    project     = local.workload
    environment = local.env
    managed_by  = "terraform"
  }
}
