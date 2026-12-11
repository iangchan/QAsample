variable "environment" {
  type        = string
  description = "Environment name, used in resource names and tags."

  validation {
    condition     = contains(["dev", "qa", "prod"], var.environment)
    error_message = "Environment must be dev, qa or prod."
  }
}

variable "location" {
  type        = string
  description = "Azure region for every resource."
  default     = "centralus"
}

variable "github_repository" {
  type        = string
  description = "GitHub repository (owner/name) whose deploy workflows may sign in to this environment through OIDC."
  default     = "iangchan/QAsample"
}

variable "ghcr_username" {
  type        = string
  description = "GitHub account that owns the GHCR image. Used to pull while the image is private."
  default     = "iangchan"
}

variable "sql_admin_object_id" {
  type        = string
  description = "Entra object ID of the SQL server's admin (a person or group). Not taken from the signed-in identity, so a pipeline run can't replace the admin."
}

variable "free_limit_exhaustion_behavior" {
  type        = string
  description = "What the free SQL database does when its monthly free allowance is used up: AutoPause (stop until next month) or BillOverUsage (keep running, pay for the extra)."
  default     = "BillOverUsage"

  validation {
    condition     = contains(["AutoPause", "BillOverUsage"], var.free_limit_exhaustion_behavior)
    error_message = "Must be AutoPause or BillOverUsage."
  }
}

variable "test_hooks_enabled" {
  type        = bool
  description = "Register the /api/test/* hooks (dev and QA only, spec 10.3)."
  default     = true
}
