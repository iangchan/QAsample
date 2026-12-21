terraform {
  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "~> 5.16"
    }
    random = {
      source  = "hashicorp/random"
      version = "~> 3.9"
    }
    grafana = {
      source  = "grafana/grafana"
      version = "~> 5.3"
    }
  }

  required_version = ">= 1.17"
}
