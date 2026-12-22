#!/usr/bin/env bash
# Send all of a Container App's traffic to one revision, by name (spec DEP-12).
#
#   set-traffic.sh <resource group> <container app> <revision>
#
# Replaces the whole traffic list with that one revision. "az containerapp ingress traffic set"
# merges into the list instead, so revisions that once had traffic (including the "latest
# revision" entry Terraform creates the app with) stay listed at 0%, and turned-off revisions
# pile up in it. The PATCH below is the one that command sends, with the list built here.
set -euo pipefail

resource_group=$1
app=$2
revision=$3

here=$(dirname "$0")
"$here/wait-idle.sh" "$resource_group" "$app"

id=$(az containerapp show --resource-group "$resource_group" --name "$app" --query id --output tsv)
body=$(jq -n --arg r "$revision" \
  '{properties: {configuration: {ingress: {traffic: [{revisionName: $r, weight: 100}]}}}}')

az rest --method patch --url "https://management.azure.com$id?api-version=2024-03-01" \
  --body "$body" --output none

# The PATCH returns before Azure has applied it: wait until the app reports the new list.
deadline=$((SECONDS + 300))
until [ "$(az containerapp ingress traffic show --resource-group "$resource_group" --name "$app" \
            --output json | jq -c '[.[] | {revisionName, weight}]')" = "[{\"revisionName\":\"$revision\",\"weight\":100}]" ]; do
  if [ $SECONDS -ge $deadline ]; then
    echo "::error::$app's traffic didn't change to $revision=100 within 5 minutes."
    exit 1
  fi
  sleep 10
done
# ... and until Azure has finished applying it, so the next change isn't refused.
"$here/wait-idle.sh" "$resource_group" "$app"
echo "Traffic: $revision 100%."
