#!/usr/bin/env bash
# One-time database setup after `terraform apply` creates (or recreates) an environment
# (spec DB-05): runs infra/sql/grant-identities.sql, and for prod also the maintenance
# identity's grant and the app's DENY on audit history (AU-03). Safe to run again.
#
#   scripts/grant-sql-identities.sh dev|qa|prod
#
# Needs: Terraform applied for that environment, infra/.env filled in (see infra/.env.example),
# go-sqlcmd (https://github.com/microsoft/go-sqlcmd) on PATH or in $SQLCMD, and az signed in
# (az login) as the SQL admin, the Entra account in sql_admin_object_id.
#
# It opens the SQL server's firewall to this machine's public IP for the duration of the run,
# and removes that rule again on exit, even if the grants fail.
set -euo pipefail

env="${1:-}"
case "$env" in
  dev | qa | prod) ;;
  *) echo "Usage: $0 dev|qa|prod" >&2; exit 2 ;;
esac

root=$(cd "$(dirname "$0")/.." && pwd)
sqlcmd="${SQLCMD:-sqlcmd}"
if ! command -v "$sqlcmd" > /dev/null; then
  echo "go-sqlcmd not found. Install it, or set SQLCMD to its path." >&2
  exit 1
fi

# Identifiers only (subscription and tenant), for Terraform's azurerm backend and provider.
if [ -f "$root/infra/.env" ]; then
  set -a
  # shellcheck disable=SC1091
  source "$root/infra/.env"
  set +a
fi
tf() { terraform -chdir="$root/infra/envs/$env" output -raw "$1"; }

group=$(tf resource_group_name)
fqdn=$(tf sql_server_fqdn)
server=${fqdn%%.*}
db=$(tf sql_database_name)
app=$(tf app_identity_name)
deploy=$(tf deploy_identity_name)

ip=$(curl -fsS https://api.ipify.org)
rule="grants-$(date +%s)"
echo "Opening $server's firewall to $ip as rule $rule."
az sql server firewall-rule create -g "$group" -s "$server" -n "$rule" \
  --start-ip-address "$ip" --end-ip-address "$ip" --output none
trap 'az sql server firewall-rule delete -g "$group" -s "$server" -n "$rule" --output none
      echo "Removed firewall rule $rule."' EXIT

run_sql() {
  "$sqlcmd" -S "tcp:$fqdn,1433" -d "$db" --authentication-method ActiveDirectoryDefault -b -l 60 "$@"
}

# A serverless database that was paused, or has just been created, can take a minute to
# accept connections, so the first script is retried a few times.
for attempt in 1 2 3 4; do
  if run_sql -v AppIdentity="$app" DeployIdentity="$deploy" -i "$root/infra/sql/grant-identities.sql"; then
    echo "Granted the app and deploy identities (attempt $attempt)."
    break
  fi
  if [ "$attempt" -eq 4 ]; then
    echo "The grants failed 4 times. See the errors above." >&2
    exit 1
  fi
  echo "Attempt $attempt failed. Retrying in 30 seconds."
  sleep 30
done

if [ "$env" = prod ]; then
  maintenance=$(tf maintenance_identity_name)
  run_sql -v MaintenanceIdentity="$maintenance" -i "$root/infra/sql/grant-maintenance-identity.sql"
  echo "Granted the maintenance identity."
  # The audit table exists only after the first migration, which the first deploy applies.
  run_sql -Q "IF OBJECT_ID(N'dbo.AuditEntries') IS NOT NULL
                DENY UPDATE, DELETE ON dbo.AuditEntries TO [$app];
              ELSE
                PRINT 'dbo.AuditEntries does not exist yet: deploy once, then run this script again for the DENY.';"
fi
