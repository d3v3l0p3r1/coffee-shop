#!/usr/bin/env bash
# Gives an existing Entra user an app role of coffeeshop-api and, optionally, their store (T14).
#   infra/entra/assign-role.sh <upn> <Cashier|Barista|Manager|Owner|Admin|PosDevice|KdsDevice> [store id]
# Owners and Admins may leave the store empty: they pick a store per request with X-Store-Id.
set -euo pipefail

UPN=${1:?user principal name}
ROLE=${2:?app role}
STORE=${3:-}
GRAPH=https://graph.microsoft.com/v1.0

API_APP_ID=$(az ad app list --display-name coffeeshop-api --query "[0].appId" -o tsv)
[ -n "$API_APP_ID" ] || { echo "Run infra/entra/setup-entra.sh first." >&2; exit 1; }
SP=$(az ad sp show --id "$API_APP_ID" --query id -o tsv)
ROLE_ID=$(az ad sp show --id "$API_APP_ID" --query "appRoles[?value=='$ROLE'].id | [0]" -o tsv)
[ -n "$ROLE_ID" ] || { echo "Unknown role $ROLE." >&2; exit 1; }
USER_ID=$(az ad user show --id "$UPN" --query id -o tsv)

if [ -n "$STORE" ]; then
  az rest --method PATCH --url "$GRAPH/users/$USER_ID" --body "{\"extension_${API_APP_ID//-/}_storeId\": \"$STORE\"}" >/dev/null
fi

if ! az rest --method GET --url "$GRAPH/servicePrincipals/$SP/appRoleAssignedTo" \
    --query "value[?principalId=='$USER_ID' && appRoleId=='$ROLE_ID']" -o tsv | grep -q .; then
  az rest --method POST --url "$GRAPH/servicePrincipals/$SP/appRoleAssignedTo" \
    --body "{\"principalId\":\"$USER_ID\",\"resourceId\":\"$SP\",\"appRoleId\":\"$ROLE_ID\"}" >/dev/null
fi
echo "$UPN has role $ROLE${STORE:+ in store $STORE}."
