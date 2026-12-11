# Remote state storage for every environment (dev, qa, prod), each in its own state file
# inside one blob container. Apply this once, before any environment uses the backend.

provider "azurerm" {
  resource_providers_to_register = ["Microsoft.Storage"]

  # The storage account allows Entra ID sign-in only (no account keys), so the provider must
  # use Entra ID for blob operations too.
  storage_use_azuread = true

  features {}
}

data "azurerm_client_config" "current" {}

locals {
  workload = "contractdemo"
  tags = {
    project    = local.workload
    purpose    = "terraform-state"
    managed_by = "terraform"
  }
}

# Separate from the environments' resource groups, so destroying an environment can never
# delete the state that describes it.
resource "azurerm_resource_group" "tfstate" {
  name     = "rg-${local.workload}-tfstate"
  location = var.location
  tags     = local.tags
}

resource "azurerm_storage_account" "tfstate" {
  # Globally unique, 3-24 lowercase letters and digits, no hyphens. Checked as available
  # on 2026-12-10. A fixed name (no random suffix) lets the backend blocks name it directly.
  name                     = "st${local.workload}tfstate"
  resource_group_name      = azurerm_resource_group.tfstate.name
  location                 = azurerm_resource_group.tfstate.location
  account_tier             = "Standard"
  account_replication_type = "LRS" # a few cents a month; enough for a portfolio
  account_kind             = "StorageV2"

  min_tls_version                 = "TLS1_2"
  https_traffic_only_enabled      = true
  allow_nested_items_to_be_public = false # no anonymous access to any blob
  shared_access_key_enabled       = false # no account keys or SAS tokens: Entra ID sign-in only
  default_to_oauth_authentication = true  # the portal uses Entra ID too

  blob_properties {
    # Every state write keeps the previous version, so a bad apply or corrupted state can be
    # rolled back by restoring an older version of the blob.
    versioning_enabled = true

    delete_retention_policy {
      days = 30 # a deleted state blob can be recovered for 30 days
    }
    container_delete_retention_policy {
      days = 30
    }
  }

  tags = local.tags

  lifecycle {
    prevent_destroy = true # terraform destroy here would lose every environment's state
  }
}

resource "azurerm_storage_container" "tfstate" {
  name                  = "tfstate"
  storage_account_id    = azurerm_storage_account.tfstate.id
  container_access_type = "private"
}

# Reading and writing state needs a data-plane role: being the subscription Owner isn't enough
# once account keys are disabled. The GitHub Actions identity gets the same role later (OIDC).
resource "azurerm_role_assignment" "state_admin" {
  scope                = azurerm_storage_account.tfstate.id
  role_definition_name = "Storage Blob Data Contributor"
  principal_id         = data.azurerm_client_config.current.object_id
}
