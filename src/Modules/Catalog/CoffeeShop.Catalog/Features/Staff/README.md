---
tags:
  - type/feature
  - module/catalog
  - status/final
  - phase/mvp
aliases:
  - Staff feature
---

# Catalog · Staff

Staff profiles and PIN sign-in on shared POS/KDS tablets (task [[docs/plan/tasks/T14-staff-identity-and-roles|T14]]). Lives in Catalog by design choice ([[docs/adr/0015-staff-pins-in-catalog|ADR-015]]). Part of [[src/Modules/Catalog/README|Catalog]]; authentication and policies come from [[src/BuildingBlocks/CoffeeShop.Security/README|Security]].

| File | Role |
|---|---|
| `Staff.cs` | `StaffMember` (`catalog.staff`, `[Audited]`): store, display name, role (check constraint: Cashier, Barista, Manager, Owner), Entra object id, PIN hash/salt/iterations (`[AuditIgnore]`), `PinSetAt`, failed attempts, `LockedUntil`, active flag. `CheckPin`: 5 wrong PINs → locked 5 minutes, even the right PIN is refused while locked; `SetPin` lifts a lock. |
| `PinHasher.cs` | 4–6 ASCII digits; PBKDF2-HMAC-SHA256, 600,000 iterations, 16-byte salt, fixed-time compare. Iterations stored per row. |
| `StaffEndpoints.cs` | Endpoints below; concurrent wrong PINs on one profile retry on the `xmin` conflict, so no attempt is lost. |
| `StaffContracts.cs`, `StaffValidator.cs` | Request/response records (never PIN data) and validation; only an Owner/Admin creates, changes or resets an Owner profile. |

| Method | Path | Policy | |
|---|---|---|---|
| GET | `/api/catalog/staff/roster` | Device | active staff of the device's store: `id, displayName, role` |
| POST | `/api/catalog/staff/pin-sessions` | Device | `{ staffId, pin }` → 200 `{ staffToken, expiresAt, staff }`; 401 wrong PIN, unknown, inactive or other-store staff; 423 locked (`lockedUntil`, `retryAfter` seconds) |
| GET | `/api/catalog/staff?activeOnly=`, `/api/catalog/staff/{id}` | Manager | profiles with `lockedUntil` and `pinSetAt` |
| POST | `/api/catalog/staff` | Manager | `{ id?, displayName, role, pin, entraObjectId? }` → 201; same `id` again → 200 with the original |
| PUT | `/api/catalog/staff/{id}` | Manager | `{ displayName, role, isActive, entraObjectId? }`; `isActive=false` deactivates |
| POST | `/api/catalog/staff/{id}/pin` | Manager | `{ pin }` → 204, lifts a lockout |
| GET | `/api/catalog/.well-known/staff-jwks.json` | anonymous | public keys of staff tokens |

The client then sends `Authorization: Bearer <device token>` + `X-Staff-Token: <staffToken>`. Every create, change, deactivation and PIN reset is in `catalog.audit_log` with before/after values; sign-in attempts are not (they only touch ignored columns).

Tests (`CoffeeShop.Catalog.Tests`): `PinTests` (unit), `StaffApiTests` and `PolicyMatrixTests` (Integration: host with only Catalog, Postgres container, fake Entra).
