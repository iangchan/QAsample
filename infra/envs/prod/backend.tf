# State lives in Azure Blob Storage (created by infra/bootstrap), not on one machine.
# Azure blob leases lock the state during plan and apply, so two runs can't write at once.
terraform {
  backend "azurerm" {
    resource_group_name  = "rg-contractdemo-tfstate"
    storage_account_name = "stcontractdemotfstate"
    container_name       = "tfstate"
    key                  = "prod.terraform.tfstate" # one file per environment
    use_azuread_auth     = true                     # Entra ID sign-in; the account has no keys
  }
}
