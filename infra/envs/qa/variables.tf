variable "sql_admin_object_id" {
  type        = string
  description = "Entra object ID of the SQL server's admin (a person or group). Not taken from the signed-in identity, so a pipeline run can't replace the admin."
}
