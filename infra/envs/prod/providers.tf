# Subscription and tenant come from ARM_SUBSCRIPTION_ID and ARM_TENANT_ID (infra/.env locally,
# GitHub repository variables in CI), so no IDs are written here.
provider "azurerm" {
  # azurerm 5.x registers no Azure resource providers by default: list the ones this config uses.
  resource_providers_to_register = [
    "Microsoft.App",                 # Container Apps
    "Microsoft.OperationalInsights", # Log Analytics
    "Microsoft.Sql",
    "Microsoft.KeyVault",
    "Microsoft.ManagedIdentity",
    "Microsoft.Consumption", # the cost budget
  ]

  features {}
}

# azapi talks to the Azure Resource Manager API directly. Used where azurerm has no
# argument for a setting (the SQL free offer).
provider "azapi" {}
