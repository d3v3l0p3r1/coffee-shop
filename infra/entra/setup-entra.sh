#!/usr/bin/env bash
# One-time (safe to re-run): Entra ID app registrations for staff sign-in (T14). Run as an Entra admin of the shop's
# tenant (T02 B8) with `az login`. Prints the host settings to put into main.bicepparam / the environment.
#   infra/entra/setup-entra.sh <pos origin> <admin origin>
#   e.g. infra/entra/setup-entra.sh https://pos.myshop.com https://admin.myshop.com
set -euo pipefail

POS_ORIGIN=${1:?POS origin, e.g. https://pos.myshop.com}
ADMIN_ORIGIN=${2:?admin origin, e.g. https://admin.myshop.com}
API_URI=${COFFEESHOP_API_URI:-api://coffeeshop-api}
GRAPH=https://graph.microsoft.com/v1.0
TENANT=$(az account show --query tenantId -o tsv)

# Stable ids (uuid5 of the role name), so re-runs update instead of duplicating. Never change them once in use.
SCOPE_ID=31a021cb-050d-5a2e-877a-a838f7976907
declare -A ROLE_IDS=(
  [Cashier]=0cbff632-df93-5f1b-b9b9-6855fda7c605
  [Barista]=8fdfd69e-c446-597b-abb1-6c775200bcd1
  [Manager]=243e2cdc-984e-574a-9b1b-02d76077bc04
  [Owner]=7866232f-ea4b-54f9-9e05-ac0728df916c
  [Admin]=425780f3-c0e9-5b28-8169-ff83a7e84596
  [PosDevice]=17c7fc5f-09c6-5988-8874-cc3af83699b2
  [KdsDevice]=a5372704-c35e-549c-a702-fa3713ea155a
)

ensure_app() {
  local id
  id=$(az ad app list --display-name "$1" --query "[0].appId" -o tsv)
  if [ -z "$id" ]; then
    id=$(az ad app create --display-name "$1" --sign-in-audience AzureADMyOrg --query appId -o tsv)
  fi
  az ad sp show --id "$id" >/dev/null 2>&1 || az ad sp create --id "$id" >/dev/null
  echo "$id"
}
object_id() { az ad app show --id "$1" --query id -o tsv; }

# 1. coffeeshop-api: scope `access`, the app roles, the storeId directory extension emitted in access tokens.
API_APP_ID=$(ensure_app coffeeshop-api)
API_OBJECT_ID=$(object_id "$API_APP_ID")
EXTENSION="extension_${API_APP_ID//-/}_storeId"
if ! az rest --method GET --url "$GRAPH/applications/$API_OBJECT_ID/extensionProperties" --query "value[?name=='$EXTENSION']" -o tsv | grep -q .; then
  az rest --method POST --url "$GRAPH/applications/$API_OBJECT_ID/extensionProperties" \
    --body '{"name":"storeId","dataType":"String","targetObjects":["User"]}' >/dev/null
fi

roles=""
for role in Cashier Barista Manager Owner Admin PosDevice KdsDevice; do
  roles+="{\"id\":\"${ROLE_IDS[$role]}\",\"value\":\"$role\",\"displayName\":\"$role\",\"description\":\"Coffee shop $role\",\"allowedMemberTypes\":[\"User\"],\"isEnabled\":true},"
done
az rest --method PATCH --url "$GRAPH/applications/$API_OBJECT_ID" --body "{
  \"identifierUris\": [\"$API_URI\"],
  \"api\": {
    \"requestedAccessTokenVersion\": 2,
    \"oauth2PermissionScopes\": [{
      \"id\": \"$SCOPE_ID\", \"value\": \"access\", \"type\": \"User\", \"isEnabled\": true,
      \"adminConsentDisplayName\": \"Use the coffee shop API\", \"adminConsentDescription\": \"POS, KDS and back office call the API as the signed-in user or device.\",
      \"userConsentDisplayName\": \"Use the coffee shop API\", \"userConsentDescription\": \"Use the coffee shop API.\"
    }]
  },
  \"appRoles\": [${roles%,}],
  \"optionalClaims\": { \"accessToken\": [{ \"name\": \"$EXTENSION\", \"source\": \"user\", \"essential\": false }] }
}" >/dev/null
# Only users with an app role get a token (device accounts, staff, owners).
az ad sp update --id "$API_APP_ID" --set appRoleAssignmentRequired=true >/dev/null

# 2. SPAs (PKCE, no secrets): POS + KDS PWA, back office.
spa() {
  local name=$1 origin=$2 app object
  app=$(ensure_app "$name")
  object=$(object_id "$app")
  az rest --method PATCH --url "$GRAPH/applications/$object" --body "{
    \"spa\": { \"redirectUris\": [\"$origin/authentication/login-callback\", \"https://localhost:7100/authentication/login-callback\"] },
    \"requiredResourceAccess\": [{ \"resourceAppId\": \"$API_APP_ID\", \"resourceAccess\": [{ \"id\": \"$SCOPE_ID\", \"type\": \"Scope\" }] }]
  }" >/dev/null
  az ad app permission admin-consent --id "$app" >/dev/null 2>&1 || echo "Grant admin consent for $name in the portal (Enterprise apps > $name > Permissions)." >&2
  echo "$app"
}
POS_APP_ID=$(spa coffeeshop-pos "$POS_ORIGIN")
ADMIN_APP_ID=$(spa coffeeshop-admin "$ADMIN_ORIGIN")

cat <<OUT
Done. Host settings (main.bicepparam reads these environment variables):
  export COFFEESHOP_ENTRA_API_CLIENT_ID=$API_APP_ID
  export COFFEESHOP_ENTRA_STORE_CLAIM=$EXTENSION
PWA settings: tenant $TENANT, POS/KDS client id $POS_APP_ID, back office client id $ADMIN_APP_ID, scope $API_URI/access
Next: infra/entra/assign-role.sh for managers and owners, infra/entra/add-device.sh for each tablet.
OUT
