output "token_vault_name" {
  description = "Where to store grafana-terraform-token and grafana-synthetics-token."
  value       = azurerm_key_vault.tokens.name
}

output "probe_names" {
  description = "Grafana's public probe locations, for var.probes."
  value       = sort(keys(data.grafana_synthetic_monitoring_probes.all.probes))
}
