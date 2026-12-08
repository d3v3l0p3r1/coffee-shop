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

Entra ID setup for staff sign-in (task [[docs/plan/tasks/T14-staff-identity-and-roles|T14]]). Scripts use `az` and Microsoft Graph through `az rest`; run them as an Entra admin of the shop's tenant. All are safe to re-run. Part of [[infra/README|infra]]; the API side is [[src/BuildingBlocks/CoffeeShop.Security/README|Security]].

| Script | Does |
|---|---|
| `setup-entra.sh <pos origin> <admin origin>` | `coffeeshop-api` (Web API): identifier URI `api://coffeeshop-api` (override with `COFFEESHOP_API_URI`), scope `access`, v2 tokens, app roles `Cashier`, `Barista`, `Manager`, `Owner`, `Admin`, `PosDevice`, `KdsDevice` (fixed ids), role assignment required, directory extension `storeId` on users emitted as optional access-token claim `extension_<appId>_storeId`. `coffeeshop-pos` (POS and KDS PWAs) and `coffeeshop-admin` (back office): SPA with PKCE, redirect `<origin>/authentication/login-callback` + localhost, delegated `access` with admin consent. Prints `COFFEESHOP_ENTRA_API_CLIENT_ID` and `COFFEESHOP_ENTRA_STORE_CLAIM` for `main.bicepparam`. |
| `assign-role.sh <upn> <role> [store id]` | Gives a user an app role and sets their store (the Manhattan shop is `019b0000-0000-7000-8000-000000000001`, seeded by `migrate`, T17). Managers: `Manager` + store. Owners/Admins may omit the store and send `X-Store-Id`. |
| `add-device.sh <upn> <PosDevice\|KdsDevice> <store id>` | Creates one tablet's account (`pos-01@…`), prints its password once, assigns role and store. Sign in once on the tablet; MSAL keeps it signed in, a manager signs it in again if the refresh token expires. |

Staff who only use the shared tablets (cashiers, baristas) need **no** Entra account: a manager creates their profile and PIN in the back office (`POST /api/catalog/staff`, see [[src/Modules/Catalog/CoffeeShop.Catalog/Features/Staff/README|Staff]]).

Open points (Azure is not deployed yet, so none of this has run against a real tenant):
- Conditional Access for device accounts (shop IP / compliant device) needs Entra ID P1. Without it: device account + PIN + 12 h staff sessions + shop Wi-Fi.
- If the tenant's app management policy refuses `api://coffeeshop-api`, set `COFFEESHOP_API_URI=api://<appId>` and put the same value into `entraApiAudience`.
- Check once in a real token that the store claim arrives under the printed name.
