# Same state storage as the environments (infra/bootstrap), in a file of its own.
terraform {
  backend "azurerm" {
    resource_group_name  = "rg-contractdemo-tfstate"
    storage_account_name = "stcontractdemotfstate"
    container_name       = "tfstate"
    key                  = "monitoring.terraform.tfstate"
    use_azuread_auth     = true
  }
}
