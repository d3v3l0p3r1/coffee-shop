---
tags:
  - type/project
  - layer/building-block
  - status/final
  - phase/mvp
aliases:
  - Security
  - CoffeeShop.Security
---

# CoffeeShop.Security

Staff identity, roles and authorization (task [[docs/plan/tasks/T14-staff-identity-and-roles|T14]], plan §10). Used by the host and, after an extraction (T44), by every service. Part of [[src/BuildingBlocks/README|BuildingBlocks]]. Tests: `CoffeeShop.Security.Tests` in [[tests/Integration/README|tests/Integration]] (no Docker).

## How a request is authenticated

1. `Authorization: Bearer <Entra access token>` for `coffeeshop-api` (scheme `Entra`, JWT bearer, `MapInboundClaims=false`). Managers and owners sign in with their own account (MFA); each POS/KDS tablet signs in once with its device account (`pos-01@…`, roles `PosDevice` / `KdsDevice`).
2. The default scheme `CoffeeShop` (`CoffeeShopAuthenticationHandler`) builds the effective principal:
   - **store**: the claim named by `Security:Entra:StoreIdClaim` (the directory extension `extension_<appId>_storeId`, see [[infra/entra/README|infra/entra]]) or `store_id`. An Owner or Admin without one may send `X-Store-Id` (checked against their stores once stores exist, T17).
   - **staff on a shared device**: with a device token, a valid `X-Staff-Token` for the same store and device adds `staff_id`, `device_id` and the staff role; roles become *staff role + device role*. A missing, invalid, expired (12 h) or foreign (other store or device) staff token is ignored: the request keeps device-only rights, so cashier actions get 403.
   - **manager override**: a valid `X-Override-Token` of a Manager or Owner for the same store and device adds `override_staff_id`.
   - **customer** (T36): a token the `Entra` scheme refuses is tried against the scheme `Customers` (the customer tenant, Entra External ID, `Security:Customers`). A customer principal has only `oid` and the role `Customer`: roles in the token, `store_id`, `X-Store-Id`, staff and override tokens are all ignored, and no staff policy accepts `Customer`. A staff-tenant token (the development issuer's) that claims `Customer` is treated the same way.
3. `UseCoffeeShopAuthentication()` = `UseAuthentication`, copy store and actor into Persistence's `ScopeContext` (store filter, `updated_by`, `audit_log`: actor = staff id else object id, `ApprovedBy` = override manager), `UseAuthorization`.

## Pieces

| Type | Role |
|---|---|
| `AddCoffeeShopAuthentication()` | Entra JWT bearer + customer JWT bearer (`CustomerScheme` = `Customers`, T36) + `CoffeeShop` scheme (default) + policies + `ICurrentUser` + staff tokens. **Default deny** (T15): the fallback policy requires a signed-in caller, so endpoints without roles still need a token; anonymous ones say `AllowAnonymous`. On `/hubs/*` only, tokens may come as query parameters `access_token`, `staff_token`, `override_token` (browsers cannot set WebSocket headers). |
| `DevelopmentIssuer` | `Security:DevelopmentIssuer:Enabled=true` (Development only, the host refuses to start with it elsewhere): `MapDevelopmentIssuer()` maps `POST /dev/token` `{ roles, storeId, objectId? }` → `{ accessToken, objectId, expiresAt }`, accepted like an Entra token. Used by the AppHost, the walking-skeleton test and PWA work before the tenant exists. |
| `AddStaffTokens()` | `IStaffTokenService` and the signer only (Catalog calls it, it issues tokens). |
| `ICurrentUser` | `UserObjectId`, `StaffId`, `DeviceId`, `StoreId`, `Roles`, `IsDevice`, `IsCustomer` (T36), `OverrideStaffId`, `ActorId`. `ClaimsCurrentUser` reads any principal. |
| `CoffeeShopRoles`, `CoffeeShopClaims`, `CoffeeShopHeaders` | Names of roles, claims (`oid`, `roles`, `store_id`, `device_id`, `staff_id`, `override_staff_id`) and headers. |
| `CoffeeShopPolicies` | `Cashier` (Cashier, Manager, Owner), `Barista` (Barista, Manager, Owner), `Staff` (Cashier, Barista, Manager, Owner; reading an order, T18), `Kitchen` (Barista, Manager, Owner, KdsDevice; KDS tickets, T19), `Manager` (Manager, Owner, Admin), `Owner` (Owner, Admin), `Device` (PosDevice, KdsDevice), `DeviceOrManager` (PosDevice, KdsDevice, Manager, Owner, Admin; the menu, T16), `Customer` (Customer), `CustomerOrCashier` (Customer, Cashier, Manager, Owner; rewards, T36), `ManagerOverride` (a Manager, or an override token). `RequireManagerOverride()` for refunds (T25, which also reads the `override_role` claim for owner-only refunds) and voids. `endpoint.RequiredPolicies()` for the policy matrix tests. |
| `IStaffTokenService` | Issues and validates staff tokens: JWT RS256, `iss=coffeeshop-staff`, `aud=coffeeshop-api`, `sub`, `role`, `store_id`, `device_id`, `exp` ≤ 12 h. `GetJwksAsync` for the JWKS. |
| `IStaffTokenSigner` | `KeyVaultStaffTokenSigner`: key `staff-token-signing` in Key Vault, signed with `CryptographyClient.SignDataAsync` (the private key never leaves the vault), `kid` = key version, every enabled version verifies (rotation-safe). `LocalStaffTokenSigner`: in-memory key for Development and tests; Production refuses to start without `KeyVault:Uri`. |
| `MapStaffTokenJwks(pattern)` | Anonymous JWKS endpoint (Catalog maps `/api/catalog/.well-known/staff-jwks.json`). |

Tokens and PINs are never logged; a rejected staff token logs only the header name.

## Configuration (`Security`)

| Key | Default | |
|---|---|---|
| `Entra:Instance` | `https://login.microsoftonline.com/` | |
| `Entra:TenantId` | empty | empty: Entra tokens are not accepted (local runs; tests use a fake issuer) |
| `Entra:Audiences` | `["api://coffeeshop-api"]` | Azure adds the API client id |
| `Entra:StoreIdClaim` | `store_id` | Azure: `extension_<appId>_storeId` |
| `Customers:Authority` | empty | customer tenant, `https://<subdomain>.ciamlogin.com/<tenant id>/v2.0` (Bicep `customerAuthority`); empty: customer tokens are not accepted |
| `Customers:Audiences` | `["api://coffeeshop-customer-api"]` | |
| `StaffToken:Issuer` / `Audience` | `coffeeshop-staff` / `coffeeshop-api` | |
| `StaffToken:Lifetime` | `12:00:00` | capped at 12 h |
| `StaffToken:KeyVaultUri` | `KeyVault:Uri` | empty outside Production: in-memory key |
| `StaffToken:KeyName` | `staff-token-signing` | created by `infra/scripts/create-staff-token-key.sh` |

After an extraction a service validates staff tokens with the same key set; fetching the JWKS over HTTP instead of in-process is part of T44.

Test helpers: [[src/BuildingBlocks/CoffeeShop.Security.Testing/README|Security.Testing]].
