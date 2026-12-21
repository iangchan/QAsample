variable "grafana_url" {
  type        = string
  description = "The Grafana Cloud stack's address. Not secret."
  default     = "https://largecandy419.grafana.net"
}

variable "synthetics_api_url" {
  type        = string
  description = "Synthetic Monitoring's API for the stack's region (Canada East). Not secret."
  default     = "https://synthetic-monitoring-api-ca-east-0.grafana.net"
}

variable "metrics_data_source" {
  type        = string
  description = "Name of the stack's Prometheus data source, where the app's metrics and the uptime check's results are."
  default     = "grafanacloud-largecandy419-prom"
}

variable "prod_url" {
  type        = string
  description = "Prod's address, checked from outside."
  default     = "https://ca-contractdemo-prod.yellowbeach-8e367f78.centralus.azurecontainerapps.io"
}

variable "probes" {
  type        = list(string)
  description = <<-EOT
    Grafana's public probe locations that check prod. Each check from each probe is one test
    execution: 2 probes every 2 minutes is about 43,000 a month, under the free 100,000.
  EOT
  default     = ["Montreal", "Ohio"] # names: terraform output probe_names
}
