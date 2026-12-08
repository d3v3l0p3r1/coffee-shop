#!/usr/bin/env bash
# One-time (safe to re-run): the RSA key that signs staff session tokens (T14). Not in Bicep, so that re-running the
# deployment never adds a key version. Key Vault rotates it every 180 days; the host verifies tokens against every
# enabled version, so a rotation does not sign anyone out. Run as an owner with Key Vault Crypto Officer on the vault.
#   infra/scripts/create-staff-token-key.sh <resource group>
set -euo pipefail

RG=${1:?resource group, e.g. rg-coffeeshop-prod}
VAULT=$(az keyvault list -g "$RG" --query "[0].name" -o tsv)
KEY=staff-token-signing

if ! az keyvault key show --vault-name "$VAULT" -n "$KEY" >/dev/null 2>&1; then
  az keyvault key create --vault-name "$VAULT" -n "$KEY" --kty RSA --size 2048 --ops sign verify >/dev/null
fi
az keyvault key rotation-policy update --vault-name "$VAULT" -n "$KEY" --value '{
  "lifetimeActions": [
    { "trigger": { "timeAfterCreate": "P180D" }, "action": { "type": "Rotate" } },
    { "trigger": { "timeBeforeExpiry": "P30D" }, "action": { "type": "Notify" } }
  ],
  "attributes": { "expiryTime": "P1Y" }
}' >/dev/null
echo "Key $KEY ready in $VAULT."
