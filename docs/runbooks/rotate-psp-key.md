# Runbook: rotate the PSP (Stripe) key

**When:** on a schedule (every 12 months), when someone who could see the key leaves, when a key may have leaked (it was pasted in a chat, a log, a commit), or when Stripe asks. A leaked key is a security incident too: also follow [[docs/runbooks/security-incident-and-breach-notification|security incident]].

The host reads two secrets from Key Vault `kv-coffeeshop-<suffix>` at start-up (and every hour): `Psp--Stripe--ApiKey` (a **restricted key**, `rk_live_…`) and `Psp--Stripe--WebhookSecret` (`whsec_…`). Nobody keeps a copy anywhere else.

## Checks

1. Who can do it: the owner (Stripe account admin) and someone with *Key Vault Secrets Officer* on the vault.
2. The shop is quiet (outside a rush), or closed. A rotation takes about 10 minutes; card payments keep working throughout when the steps are followed in order.

## Steps: API key

1. Stripe Dashboard → Developers → API keys → the restricted key `coffeeshop-host` → **Roll key**. Choose an expiry for the old key (1 hour; *now* only if it leaked). Copy the new key once; it is not shown again.
2. Store it as a new secret version:
   ```bash
   KV=$(az keyvault list -g rg-coffeeshop-prod --query "[0].name" -o tsv)
   az keyvault secret set --vault-name $KV --name Psp--Stripe--ApiKey --value "<rk_live_…>" --output none
   ```
   (Paste from the clipboard; do not leave it in the shell history: `history -d` or a leading space with `HISTCONTROL=ignorespace`.)
3. Restart the live revision so the Stripe client picks up the key at once:
   ```bash
   RG=rg-coffeeshop-prod; APP=ca-coffeeshop-host
   REV=$(az containerapp revision list -n $APP -g $RG --query "[?properties.trafficWeight>\`0\`].name" -o tsv)
   az containerapp revision restart -n $APP -g $RG --revision $REV
   ```
4. Check: a card payment of a small amount on a reader and its refund; no `401` to `api.stripe.com` in Application Insights → Failures.

## Steps: webhook signing secret

1. Stripe Dashboard → Developers → Webhooks → the endpoint `https://<app domain>/webhooks/psp/stripe` → **Roll secret**, old secret valid for 24 hours. During that time Stripe signs every event with both secrets, so the old one keeps working.
2. `az keyvault secret set --vault-name $KV --name Psp--Stripe--WebhookSecret --value "<whsec_…>" --output none`, restart the revision (as above).
3. Check: a test payment settles without waiting for the reconciliation job (the webhook arrived), and no `signature` warnings in the logs.

## Rollback

Until the old key expires, put it back as the current secret version (`az keyvault secret set-attributes --enabled false` on the new version, or set the old value again) and restart. After it expired: roll again in Stripe.

## Afterwards

Disable old secret versions in Key Vault after the expiry (`az keyvault secret list-versions` → `set-attributes --enabled false`). Note the date of the rotation.

## Who to call

Owner (Stripe admin). Stripe support for a leaked key. See [[docs/runbooks/README#Who to call|contacts]].
