-- One-time database setup for an environment (spec DB-05). Run it once per environment,
-- after terraform apply, as the SQL admin (the Entra account in sql_admin_object_id).
--
-- It creates database users for the two managed identities. Neither has a password: both
-- sign in with Entra ID.
--   app identity     data rights only (read and write rows)
--   deploy identity  also DDL rights, to apply migrations (used only by the pipeline)
--
-- Easiest: scripts/grant-sql-identities.sh <env>, which does all of the below for you (and, for
-- prod, grant-maintenance-identity.sql and the audit DENY too).
--
-- By hand: run with go-sqlcmd, signed in to the Azure CLI as yourself. Your IP must be allowed through
-- the SQL server's firewall first (portal: SQL server -> Networking -> Add your client IP).
-- Take the names from terraform output (app_identity_name, deploy_identity_name):
--
--   sqlcmd -S tcp:<sql_server_fqdn>,1433 -d <sql_database_name> \
--     --authentication-method ActiveDirectoryDefault -b \
--     -v AppIdentity="<app_identity_name>" DeployIdentity="<deploy_identity_name>" \
--     -i infra/sql/grant-identities.sql
--
-- Safe to run again: it skips users and role memberships that already exist.
-- Remove your firewall rule afterwards.

SET NOCOUNT ON;

-- App identity: data rights only.
IF DATABASE_PRINCIPAL_ID(N'$(AppIdentity)') IS NULL
    CREATE USER [$(AppIdentity)] FROM EXTERNAL PROVIDER;
ALTER ROLE db_datareader ADD MEMBER [$(AppIdentity)];
ALTER ROLE db_datawriter ADD MEMBER [$(AppIdentity)];

-- Deploy identity: applies migrations, which create and change tables (DDL) and insert
-- reference data and migration history rows.
IF DATABASE_PRINCIPAL_ID(N'$(DeployIdentity)') IS NULL
    CREATE USER [$(DeployIdentity)] FROM EXTERNAL PROVIDER;
ALTER ROLE db_ddladmin ADD MEMBER [$(DeployIdentity)];
ALTER ROLE db_datareader ADD MEMBER [$(DeployIdentity)];
ALTER ROLE db_datawriter ADD MEMBER [$(DeployIdentity)];

-- Prod only (DB-05, AU-03): the app may not change or delete audit history. Not applied in
-- dev and QA, where the test-hook reset clears all data. Run this for prod once the
-- AuditEntries table exists (after the first migration):
--   DENY UPDATE, DELETE ON dbo.AuditEntries TO [<app_identity_name>];
-- Prod's weekly demo reset clears audit history as a separate maintenance identity, which
-- grant-maintenance-identity.sql sets up.

SELECT name AS [user], type_desc AS [type]
FROM sys.database_principals
WHERE name IN (N'$(AppIdentity)', N'$(DeployIdentity)');
