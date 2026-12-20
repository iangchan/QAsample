#!/usr/bin/env bash
# Points a GitHub Environment (dev, qa or prod) at that environment's Azure resources, after
# `terraform apply` creates or recreates them:
#   - variables: the identifiers from Terraform's github_environment_variables output
#   - secrets:   SEED_PASSWORD, and TEST_HOOKS_KEY except in prod (no test hooks there),
#                piped from the environment's Key Vault straight into `gh secret set`
# Secret values are never printed or written to disk. Safe to run again.
#
#   scripts/github-environment.sh dev|qa|prod
#
# Needs: infra/.env filled in (see infra/.env.example), az signed in as someone who may read
# the vault's secrets (whoever runs Terraform), and gh signed in with admin rights on the repo.
set -euo pipefail

env="${1:-}"
case "$env" in
  dev | qa | prod) ;;
  *) echo "Usage: $0 dev|qa|prod" >&2; exit 2 ;;
esac

root=$(cd "$(dirname "$0")/.." && pwd)
repo="${GITHUB_REPOSITORY:-iangchan/QAsample}"

if [ -f "$root/infra/.env" ]; then
  set -a
  # shellcheck disable=SC1091
  source "$root/infra/.env"
  set +a
fi
tf() { terraform -chdir="$root/infra/envs/$env" output "$@"; }

vars=$(tf -json github_environment_variables)
for name in $(jq -r 'keys[]' <<< "$vars"); do
  gh variable set "$name" --repo "$repo" --env "$env" --body "$(jq -r --arg n "$name" '.[$n]' <<< "$vars")"
done

vault=$(tf -raw key_vault_name)
set_secret() {
  az keyvault secret show --vault-name "$vault" --name "$1" --query value -o tsv \
    | tr -d '\n' | gh secret set "$2" --repo "$repo" --env "$env"
}
set_secret seed-password SEED_PASSWORD
if [ "$env" != prod ]; then
  set_secret test-hooks-key TEST_HOOKS_KEY
fi

echo "Set $repo's $env variables, and its secrets from Key Vault $vault."
