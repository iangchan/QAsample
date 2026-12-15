#!/usr/bin/env bash
# Fills tests/ContractDemo.E2E/.env.<env> with that server's E2E secrets, read from its Key Vault.
# Each server has its own vault, so its own seed password and test-hooks key. Rerun after a
# secret is rotated (Terraform's secret_versions) to pick up the new value.
#
# Usage: scripts/e2e-secrets.sh dev|qa|prod
#
# Needs: az signed in (az login) as someone who may read the vault's secrets, e.g. whoever runs
# Terraform (it holds "Key Vault Secrets Officer"). The values go straight into the file,
# readable by you only, and are never printed.
set -euo pipefail

env="${1:-}"
case "$env" in
  dev|qa|prod) ;;
  *) echo "Usage: $0 dev|qa|prod" >&2; exit 2 ;;
esac

group="rg-contractdemo-$env"
vault=$(az keyvault list --resource-group "$group" --query '[0].name' -o tsv)
if [ -z "$vault" ]; then
  echo "No Key Vault in $group. Has Terraform been applied for $env?" >&2
  exit 1
fi

secret() {
  az keyvault secret show --vault-name "$vault" --name "$1" --query value -o tsv
}

seed_password=$(secret seed-password)
# Prod has no test hooks, so no key for them (spec 10.1, TH-01).
if [ "$env" != prod ]; then
  test_hooks_key=$(secret test-hooks-key)
fi

file="$(cd "$(dirname "$0")/.." && pwd)/tests/ContractDemo.E2E/.env.$env"
umask 077
tmp=$(mktemp "$file.XXXXXX")
{
  echo "# $env's E2E secrets, from Key Vault $vault by scripts/e2e-secrets.sh. Don't edit: rerun the script."
  # Single quotes: the seed password may contain # or $, which mean something unquoted.
  echo "SEED_PASSWORD='$seed_password'"
  if [ -n "${test_hooks_key:-}" ]; then
    echo "TEST_HOOKS_KEY='$test_hooks_key'"
  fi
} > "$tmp"
mv "$tmp" "$file"

echo "Wrote $file from $vault."
