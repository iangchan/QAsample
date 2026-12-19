terraform {
  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "~> 5.16"
    }
  }

  required_version = ">= 1.17"

  # No backend block: this configuration creates the backend, so its own state stays local
  # (infra/bootstrap/terraform.tfstate, ignored by git). If it's lost, the resources can be
  # imported back. It's rarely changed after the first apply.
  #
  # The state DOES hold secrets: azurerm records the storage account's access keys, even though
  # shared_access_key_enabled = false makes Azure reject them. Keep the file private
  # (chmod 600) and never copy it anywhere. If it's ever exposed, rotate both keys; nothing
  # uses them, so that's safe at any time:
  #   az storage account keys renew -g rg-contractdemo-tfstate -n stcontractdemotfstate --key key1 --output none
  #   az storage account keys renew -g rg-contractdemo-tfstate -n stcontractdemotfstate --key key2 --output none
  # (Rotated on 2026-12-19 after a Trivy secret scan of the working tree found them.)
}
