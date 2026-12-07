# T14 · Staff identity, roles and POS PIN switch

**Phase:** 2 Core ordering (weeks 6–9) · **Estimate:** M–L

## Goal
Staff sign in safely and quickly: managers and owners with Entra ID; POS and KDS devices with a device account; cashiers and baristas switch user on a shared tablet with a PIN. Every API knows who did what (`staffId`, role, `storeId`).

## Plan refs
§10 (staff identity, app roles, PIN switch, audit), §5 (host validates tokens; after extraction services re-validate).

## Depends on
T02 B8 (Entra tenant), T05, T06, T11. Used by every API task.

## Scope
**In:** Entra app registrations and roles; device accounts; staff profiles and PIN login (hosted in Catalog, **design choice**, ADR-015); staff session token; `ICurrentUser` library; authorization policies; audit logging of admin actions.
**Out:** customer identity (T36); host API surface (T15).

## Design

### Entra ID setup (scripted in `infra/entra/` with Microsoft Graph PowerShell or Bicep Graph extension)
| App registration | Type | Notes |
|---|---|---|
| `coffeeshop-api` | Web API | Exposes scope `api://coffeeshop-api/access`. App roles: `Cashier`, `Barista`, `Manager`, `Owner`, `Admin`, `PosDevice`, `KdsDevice`. |
| `coffeeshop-pos` | SPA (PKCE) | Used by POS and KDS PWAs. Redirect `https://pos.<domain>/authentication/login-callback`, localhost for dev. |
| `coffeeshop-admin` | SPA (PKCE) | Back-office. |

- Device accounts: one Entra user per device (`pos-01@…`, `kds-01@…`), role `PosDevice`/`KdsDevice`, with Conditional Access limited to the shop's IP / compliant device when licences allow. Long-lived refresh via MSAL; re-login by a manager if expired.
- Managers / owners: their own Entra accounts with MFA, roles `Manager` / `Owner` / `Admin`.
- Each token carries `store_id`: via an app role assignment per store is not possible, so **(design choice)** use a directory extension attribute `extension_<appId>_storeId` on the user, emitted as an optional claim. Owners/Admins without the attribute may pass `X-Store-Id` (validated against their allowed stores list in Catalog).

### Staff profiles and PIN (Catalog schema, `staff` module)
```sql
create table staff (
  id uuid primary key, store_id uuid not null,
  display_name text not null,           -- first name + initial, shown on POS
  role text not null check (role in ('Cashier','Barista','Manager','Owner')),
  entra_object_id uuid null,            -- set for managers/owners
  pin_hash bytea not null, pin_salt bytea not null, pin_iterations int not null,
  failed_attempts int not null default 0, locked_until timestamptz null,
  is_active boolean not null default true,
  created_at timestamptz not null, updated_at timestamptz not null);
```
- PIN: 4–6 digits, hashed with PBKDF2-HMAC-SHA256 (`Rfc2898DeriveBytes.Pbkdf2`, 600,000 iterations, 16-byte salt). Lockout 5 failed attempts → 5 minutes. PIN reset only by Manager.

### Endpoints (Catalog module, `/api/catalog/...`)
| Method | Path | Role | Purpose |
|---|---|---|---|
| GET | `/staff/roster` | PosDevice, KdsDevice | active staff for the device's store: `id, displayName, role` (no hashes) |
| POST | `/staff/pin-sessions` | PosDevice, KdsDevice | body `{ staffId, pin }` → 200 `{ staffToken, expiresAt, staff }`, 401 on wrong PIN, 423 when locked |
| GET/POST/PUT | `/staff`, `/staff/{id}` | Manager | list, create, update, deactivate |
| POST | `/staff/{id}/pin` | Manager | set/reset PIN |

### Staff session token
JWT, RS256, signed with a Key Vault key (`staff-token-signing`) through `CryptographyClient.SignDataAsync` (key never leaves Key Vault; cache signing results not needed). Claims: `iss=coffeeshop-staff`, `aud=coffeeshop-api`, `sub=staffId`, `role`, `store_id`, `device_id` (= device user oid), `exp` = 12 h max. Public keys published at `/api/catalog/.well-known/staff-jwks.json` and cached by verifiers.
Client sends: `Authorization: Bearer <device Entra token>` + `X-Staff-Token: <staff token>`.

### `CoffeeShop.Security` library (used by the host and, after extraction, by every service)
- `AddCoffeeShopAuthentication()` → Entra JWT bearer (`Microsoft.Identity.Web`) + staff token handler.
- `ICurrentUser`: `StaffId?`, `UserObjectId`, `Roles`, `StoreId`, `DeviceId?`, `IsDevice`. Rule: when a staff token is present and valid for the same `store_id` and `device_id`, effective roles = staff role; else roles from Entra token.
- Policies: `Cashier` (Cashier|Manager|Owner), `Barista` (Barista|Manager|Owner), `Manager` (Manager|Owner|Admin), `Owner` (Owner|Admin), `Device` (PosDevice|KdsDevice). Default policy requires authenticated user; endpoints opt into roles.
- **Manager override:** an endpoint marked `RequiresManagerOverride` accepts header `X-Override-Token` (a staff token of a Manager obtained by PIN in the same request flow) — used for refunds and voids.

### Audit
`audit_log` table in each module that has admin endpoints (Catalog, Payments, Inventory): `id, store_id, actor_id, actor_role, action, entity, entity_id, before jsonb, after jsonb, at`. Written in the same transaction by an EF interceptor for entities marked `[Audited]`.

## Acceptance criteria
1. A POS device signs in once with its device account; a cashier switches user with a PIN in < 2 s.
2. Five wrong PINs lock that staff member for 5 minutes (HTTP 423); other staff are unaffected.
3. A staff token from store A is rejected by APIs for store B; an expired staff token falls back to device-only rights (no cashier actions).
4. A Cashier cannot call Manager endpoints (403); with a valid manager override token the call succeeds and the audit log records both cashier and manager ids.
5. Admin changes to menu, prices, staff and stock are in `audit_log` with before/after values.
6. No PIN or hash ever appears in logs or API responses (test).

## Tests
Unit: PIN hashing/verification, lockout, effective-role resolution. Integration: token validation with a test signing key and a fake Entra issuer (`Microsoft.IdentityModel` test tokens), policy matrix test (every endpoint × role → expected status), generated from endpoint metadata.

## Open points
- Entra licence level for Conditional Access on device accounts (P1). Without it, rely on device PIN + short session and shop Wi-Fi.
