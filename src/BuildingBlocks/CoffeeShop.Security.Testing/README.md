---
tags:
  - type/project
  - layer/building-block
  - status/final
aliases:
  - Security.Testing
---

# CoffeeShop.Security.Testing

Test helpers for [[src/BuildingBlocks/CoffeeShop.Security/README|Security]] (test projects only). Part of [[src/BuildingBlocks/README|BuildingBlocks]].

| Type | Use |
|---|---|
| `TestIdentity.UseFakeEntra(services)` | The host accepts tokens signed by a test key and issuer instead of Entra. Everything else (staff tokens, policies) is the real code. |
| `TestIdentity.CreateEntraToken(oid, roles, storeId)` | An access token as Entra would issue it. |
| `TestCaller` | `Device(store)`, `User(role, store)`, `WithStaffAsync(tokens, staffId, role)` (a staff member switched in on the device), `OverrideToken`, `EffectiveRoles`; `Authorize(request)` adds the headers. |

Used by `CoffeeShop.Security.Tests` and the Catalog policy matrix (`PolicyMatrixTests`); later module tasks use the same pattern for their own matrices.
