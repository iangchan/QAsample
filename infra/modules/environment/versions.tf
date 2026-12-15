# The providers are configured by each environment's root module (infra/envs/<env>), which
# also pins their versions. Declared here so azapi resolves to Azure/azapi.
terraform {
  required_providers {
    azurerm = {
      source = "hashicorp/azurerm"
    }
    azapi = {
      source = "Azure/azapi"
    }
    random = {
      source = "hashicorp/random"
    }
  }
}
