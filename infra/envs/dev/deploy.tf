# ------------------------------------------------------------------------------------------
# Deployment identity (spec DEP-04, DB-05)
#
# GitHub Actions signs in as this identity through OIDC: no password, key or secret is
# stored in GitHub. Azure trusts a GitHub-issued token only when it comes from this
# repository AND from a job running in this environment's GitHub Environment, so a dev
# deploy job can never act on QA or prod.
#
# It is also the migration identity (DB-05): the one-time SQL script in infra/sql gives it
# DDL rights in this environment's database, separate from the app's data-only identity.
# ------------------------------------------------------------------------------------------

resource "azurerm_user_assigned_identity" "deploy" {
  name                = local.deploy_identity_name
  location            = azurerm_resource_group.main.location
  resource_group_name = azurerm_resource_group.main.name
  tags                = local.tags
}

resource "azurerm_federated_identity_credential" "github_environment" {
  name                      = "github-${var.environment}"
  user_assigned_identity_id = azurerm_user_assigned_identity.deploy.id
  issuer                    = "https://token.actions.githubusercontent.com"
  audience                  = ["api://AzureADTokenExchange"]
  # Must match the "sub" claim GitHub puts in the job's token, exactly (case-sensitive), e.g.
  # repo:iangchan@253379696/QAsample@1473967979:environment:dev
  subject = "${var.github_oidc_subject_prefix}:environment:${var.environment}"
}

# Least privilege: each role is scoped to the single resource it's needed for.

# Point the Container App at a new image.
resource "azurerm_role_assignment" "deploy_container_app" {
  scope                = azurerm_container_app.main.id
  role_definition_name = "Container Apps Contributor"
  principal_id         = azurerm_user_assigned_identity.deploy.principal_id
}

# Updating a Container App re-sends its identity settings, which Azure only accepts from
# someone allowed to assign that identity.
resource "azurerm_role_assignment" "deploy_assign_app_identity" {
  scope                = azurerm_user_assigned_identity.app.id
  role_definition_name = "Managed Identity Operator"
  principal_id         = azurerm_user_assigned_identity.deploy.principal_id
}

# Open (and close) a firewall rule for the GitHub runner's IP while migrations run.
# This role manages the server, not data in it: database rights come from the SQL script.
resource "azurerm_role_assignment" "deploy_sql_firewall" {
  scope                = azurerm_mssql_server.main.id
  role_definition_name = "SQL Server Contributor"
  principal_id         = azurerm_user_assigned_identity.deploy.principal_id
}

# Read-only view of the resource group, which the Azure CLI needs to look things up.
resource "azurerm_role_assignment" "deploy_reader" {
  scope                = azurerm_resource_group.main.id
  role_definition_name = "Reader"
  principal_id         = azurerm_user_assigned_identity.deploy.principal_id
}
