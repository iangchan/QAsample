#!/usr/bin/env bash
# Wait until a Container App has finished its last change (spec DEP-12).
#
#   wait-idle.sh <resource group> <container app>
#
# Azure refuses any change to an app while an earlier one is still being applied
# ("ContainerAppOperationInProgress"), and a traffic change keeps the app busy for a little while
# after the new traffic list is already visible. Run this before each change that follows another.
set -euo pipefail

resource_group=$1
app=$2

deadline=$((SECONDS + 300))
while true; do
  state=$(az containerapp show --resource-group "$resource_group" --name "$app" \
            --query "properties.provisioningState" --output tsv)
  case "$state" in
    Succeeded) exit 0 ;;
    Failed | Canceled)
      echo "::error::$app's last change ended as $state."
      exit 1
      ;;
  esac
  if [ $SECONDS -ge $deadline ]; then
    echo "::error::$app is still busy ($state) after 5 minutes."
    exit 1
  fi
  sleep 5
done
