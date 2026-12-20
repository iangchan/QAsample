-- One-time database setup for the demo reset's maintenance identity (spec DB-05, DM-03).
-- Prod only, where Terraform creates the identity (demo_enabled). Run it once, after
-- terraform apply, as the SQL admin, the same way as grant-identities.sql
-- (scripts/grant-sql-identities.sh prod runs both).
--
-- The maintenance identity is the only database user allowed to delete audit entries: the
-- weekly demo reset clears all data, audit history included. The app's identity keeps
-- DENY UPDATE, DELETE on dbo.AuditEntries (AU-03), so nothing reachable from a web request can
-- erase audit history. A DENY applies to the user it names only, so it doesn't reach this one.
--
--   sqlcmd -S tcp:<sql_server_fqdn>,1433 -d <sql_database_name> \
--     --authentication-method ActiveDirectoryDefault -b \
--     -v MaintenanceIdentity="<maintenance_identity_name>" \
--     -i infra/sql/grant-maintenance-identity.sql
--
-- Take the name from terraform output maintenance_identity_name. Safe to run again.

SET NOCOUNT ON;

IF DATABASE_PRINCIPAL_ID(N'$(MaintenanceIdentity)') IS NULL
    CREATE USER [$(MaintenanceIdentity)] FROM EXTERNAL PROVIDER;
ALTER ROLE db_datareader ADD MEMBER [$(MaintenanceIdentity)];
ALTER ROLE db_datawriter ADD MEMBER [$(MaintenanceIdentity)];

-- Expect one row: the user, with db_datawriter = 1.
SELECT dp.name AS [user], dp.type_desc AS [type],
       IS_ROLEMEMBER(N'db_datawriter', dp.name) AS [db_datawriter]
FROM sys.database_principals AS dp
WHERE dp.name = N'$(MaintenanceIdentity)';
