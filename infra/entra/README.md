---
tags:
  - type/folder
  - type/infra
  - status/final
  - phase/mvp
aliases:
  - Entra setup
---

# infra/entra

Entra ID setup for staff sign-in (task [[docs/plan/tasks/T14-staff-identity-and-roles|T14]]) and customer sign-in (task [[docs/plan/tasks/T36-customer-identity-and-loyalty|T36]]). Scripts use `az` and Microsoft Graph through `az rest`; run them as an Entra admin of the shop's tenant. All are safe to re-run. Part of [[infra/README|infra]]; the API side is [[src/BuildingBlocks/CoffeeShop.Security/README|Security]].

| Script | Does |
|---|---|
| `setup-entra.sh <pos origin> <admin origin>` | `coffeeshop-api` (Web API): identifier URI `api://coffeeshop-api` (override with `COFFEESHOP_API_URI`), scope `access`, v2 tokens, app roles `Cashier`, `Barista`, `Manager`, `Owner`, `Admin`, `PosDevice`, `KdsDevice` (fixed ids), role assignment required, directory extension `storeId` on users emitted as optional access-token claim `extension_<appId>_storeId`. `coffeeshop-pos` (POS and KDS PWAs) and `coffeeshop-admin` (back office): SPA with PKCE, redirect `<origin>/authentication/login-callback` + localhost, delegated `access` with admin consent. Prints `COFFEESHOP_ENTRA_API_CLIENT_ID` and `COFFEESHOP_ENTRA_STORE_CLAIM` for `main.bicepparam`. |
| `assign-role.sh <upn> <role> [store id]` | Gives a user an app role and sets their store (the Manhattan shop is `019b0000-0000-7000-8000-000000000001`, seeded by `migrate`, T17). Managers: `Manager` + store. Owners/Admins may omit the store and send `X-Store-Id`. |
| `add-device.sh <upn> <PosDevice\|KdsDevice> <store id>` | Creates one tablet's account (`pos-01@…`), prints its password once, assigns role and store. Sign in once on the tablet; MSAL keeps it signed in, a manager signs it in again if the refresh token expires. |

| `setup-customers.sh <customer app origin> <tenant subdomain>` | Customer sign-in (T36), run against the **external** tenant: `coffeeshop-customer-api` (identifier URI `api://coffeeshop-customer-api`, override with `COFFEESHOP_CUSTOMER_API_URI`; scope `access`; v2 tokens; no app roles) and `coffeeshop-customer` (the customer web app of T37: SPA with PKCE). Prints `COFFEESHOP_ENABLE_LOYALTY`, `COFFEESHOP_CUSTOMER_AUTHORITY` and `COFFEESHOP_CUSTOMER_API_AUDIENCE` for `main.bicepparam`. |

### Customer tenant (T36)

Customers sign in with **Entra External ID**, in a tenant of their own, never the staff tenant. The host accepts both issuers with separate schemes; a customer token only ever gives the role `Customer`, no store and no staff rights ([[src/BuildingBlocks/CoffeeShop.Security/README|Security]]). External ID bills per monthly active user after a free allowance; check the current numbers on the [pricing page](https://azure.microsoft.com/pricing/details/microsoft-entra-external-id/) before switching it on.

1. Entra admin center > *Tenants* > *Create* > **External** tenant, in the United States. Note its tenant id and subdomain (`<subdomain>.ciamlogin.com`).
2. `az login --tenant <external tenant id> --allow-no-subscriptions`, then `setup-customers.sh`.
3. *External Identities* > *User flows* > new **sign-up and sign-in** flow: email with one-time passcode; add Google and Apple under *All identity providers* first (each needs its developer console app). Collect no attributes beyond email: the first name, phone and consent live in the Loyalty profile, where export and deletion cover them.
4. Add `coffeeshop-customer` to the flow's *Applications*.
5. Put the printed variables into the deployment environment; the next deploy switches Loyalty on with customer sign-in.

Staff who only use the shared tablets (cashiers, baristas) need **no** Entra account: a manager creates their profile and PIN in the back office (`POST /api/catalog/staff`, see [[src/Modules/Catalog/CoffeeShop.Catalog/Features/Staff/README|Staff]]).

Open points (Azure is not deployed yet, so none of this has run against a real tenant):
- Conditional Access for device accounts (shop IP / compliant device) needs Entra ID P1. Without it: device account + PIN + 12 h staff sessions + shop Wi-Fi.
- If the tenant's app management policy refuses `api://coffeeshop-api`, set `COFFEESHOP_API_URI=api://<appId>` and put the same value into `entraApiAudience`.
- Check once in a real token that the store claim arrives under the printed name.
- Customer tenant: nothing has run against a real external tenant either. Check once that customer tokens carry `oid` and the audience `api://coffeeshop-customer-api`.
