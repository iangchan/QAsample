locals {
  workload = "contractdemo"
  env      = var.environment
  region   = var.location
  suffix   = random_string.suffix.result

  # Names follow Microsoft CAF: type-workload-environment-region, plus a random suffix
  # where Azure requires the name to be globally unique.
  resource_group_name  = "rg-${local.workload}-${local.env}"
  log_analytics_name   = "log-${local.workload}-${local.env}-${local.region}"
  container_env_name   = "cae-${local.workload}-${local.env}-${local.region}"
  container_app_name   = "ca-${local.workload}-${local.env}"
  app_identity_name    = "id-${local.workload}-${local.env}-${local.region}"
  deploy_identity_name = "id-${local.workload}-deploy-${local.env}-${local.region}"
  # The demo reset's identity (prod only, DB-05): the one database user allowed to clear audit history.
  maintenance_identity_name = "id-${local.workload}-maintenance-${local.env}-${local.region}"
  sql_server_name           = "sql-${local.workload}-${local.env}-${local.region}-${local.suffix}"
  sql_database_name         = "sqldb-${local.workload}-${local.env}"
  # Key Vault names are 3–24 characters. With hyphens, "prod" would make this 25, so no
  # delimiters here (CAF allows dropping them, as it does for storage accounts).
  key_vault_name = "kv${local.workload}${local.env}${local.suffix}"

  # The image the Container App starts with: Microsoft's public ASP.NET sample, which needs
  # no registry credentials and listens on 8080 like ours. The CI deploy job replaces it with
  # the real ContractDemo image, so Terraform never waits on an image build. Pinned by
  # digest (ADR 0015).
  placeholder_image = "mcr.microsoft.com/dotnet/samples:aspnetapp-chiseled@sha256:112b8146d1dceaf813ba4457ae340d0a9fd5fe08bb47cf65fa3003f64024a8be"

  secret_versions = merge({ jwt_signing_key = 1, test_hooks_key = 1, seed_password = 1 }, var.secret_versions)

  tags = {
    project     = local.workload
    environment = local.env
    managed_by  = "terraform"
  }
}
