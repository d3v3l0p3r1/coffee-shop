#!/usr/bin/env bash
# One-time (safe to re-run): app registrations for customer sign-in (T36) in the shop's EXTERNAL tenant (Entra External
# ID), not the staff tenant. Create the external tenant first (see README), then:
#   az login --tenant <external tenant id> --allow-no-subscriptions
#   infra/entra/setup-customers.sh <customer app origin> <external tenant subdomain>
#   e.g. infra/entra/setup-customers.sh https://order.myshop.com myshopcustomers
# Prints the host settings for main.bicepparam. The sign-up/sign-in user flow is set up in the portal (README).
set -euo pipefail

APP_ORIGIN=${1:?customer app origin, e.g. https://order.myshop.com}
SUBDOMAIN=${2:?external tenant subdomain, the part before .ciamlogin.com}
API_URI=${COFFEESHOP_CUSTOMER_API_URI:-api://coffeeshop-customer-api}
GRAPH=https://graph.microsoft.com/v1.0
TENANT=$(az account show --query tenantId -o tsv)

# Stable id (uuid5, DNS namespace, of "customer-access"), so re-runs update instead of duplicating. Never change it once in use.
SCOPE_ID=6dd5b98b-470f-54b9-b43f-8f3447f6edec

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

# 1. coffeeshop-customer-api: scope `access`, v2 tokens. No app roles: the host gives every customer token the role
#    Customer and ignores anything else in it.
API_APP_ID=$(ensure_app coffeeshop-customer-api)
API_OBJECT_ID=$(object_id "$API_APP_ID")
az rest --method PATCH --url "$GRAPH/applications/$API_OBJECT_ID" --body "{
  \"identifierUris\": [\"$API_URI\"],
  \"api\": {
    \"requestedAccessTokenVersion\": 2,
    \"oauth2PermissionScopes\": [{
      \"id\": \"$SCOPE_ID\", \"value\": \"access\", \"type\": \"User\", \"isEnabled\": true,
      \"adminConsentDisplayName\": \"Use your coffee shop account\", \"adminConsentDescription\": \"The customer app reads and changes the signed-in customer's loyalty account.\",
      \"userConsentDisplayName\": \"Use your coffee shop account\", \"userConsentDescription\": \"See your points and rewards and manage your profile.\"
    }]
  }
}" >/dev/null

# 2. coffeeshop-customer: the customer web app (T37), SPA with PKCE, no secrets.
APP_ID=$(ensure_app coffeeshop-customer)
APP_OBJECT_ID=$(object_id "$APP_ID")
az rest --method PATCH --url "$GRAPH/applications/$APP_OBJECT_ID" --body "{
  \"spa\": { \"redirectUris\": [\"$APP_ORIGIN/authentication/login-callback\", \"https://localhost:7300/authentication/login-callback\"] },
  \"requiredResourceAccess\": [{ \"resourceAppId\": \"$API_APP_ID\", \"resourceAccess\": [{ \"id\": \"$SCOPE_ID\", \"type\": \"Scope\" }] }]
}" >/dev/null
az ad app permission admin-consent --id "$APP_ID" >/dev/null 2>&1 || echo "Grant admin consent for coffeeshop-customer in the portal (Enterprise apps > coffeeshop-customer > Permissions)." >&2

cat <<OUT
Done. Host settings (main.bicepparam reads these environment variables):
  export COFFEESHOP_ENABLE_LOYALTY=true
  export COFFEESHOP_CUSTOMER_AUTHORITY=https://$SUBDOMAIN.ciamlogin.com/$TENANT/v2.0
  export COFFEESHOP_CUSTOMER_API_AUDIENCE=$API_URI
Customer app settings: authority https://$SUBDOMAIN.ciamlogin.com/, client id $APP_ID, scope $API_URI/access
Next: in the portal, add coffeeshop-customer to the sign-up/sign-in user flow (README).
OUT
