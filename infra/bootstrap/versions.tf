terraform {
  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "~> 5.16"
    }
  }

  required_version = ">= 1.17"

  # No backend block: this configuration creates the backend, so its own state stays local
  # (infra/bootstrap/terraform.tfstate, ignored by git). It holds no secrets, and if it's
  # lost the resources can be imported back. It's rarely changed after the first apply.
}
