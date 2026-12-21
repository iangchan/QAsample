# Subscription and tenant come from ARM_SUBSCRIPTION_ID and ARM_TENANT_ID (infra/.env), as for
# the environments.
provider "azurerm" {
  resource_providers_to_register = ["Microsoft.KeyVault"]
  features {}
}

# Grafana's two tokens are read from this folder's Key Vault each run. "Ephemeral" means they're
# held in memory while Terraform runs and never written to state or a plan file. The vault must
# exist and hold both tokens before anything Grafana is planned (README, "Alerts").
ephemeral "azurerm_key_vault_secret" "grafana_token" {
  name         = "grafana-terraform-token"
  key_vault_id = azurerm_key_vault.tokens.id
}

ephemeral "azurerm_key_vault_secret" "synthetics_token" {
  name         = "grafana-synthetics-token"
  key_vault_id = azurerm_key_vault.tokens.id
}

provider "grafana" {
  url             = var.grafana_url
  auth            = ephemeral.azurerm_key_vault_secret.grafana_token.value
  sm_url          = var.synthetics_api_url
  sm_access_token = ephemeral.azurerm_key_vault_secret.synthetics_token.value
}
