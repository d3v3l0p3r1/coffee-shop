---
tags:
  - type/module
  - module/catalog
  - status/scaffold
  - phase/mvp
aliases:
  - Catalog module
---

# Catalog module

Schema `catalog` · routes `/api/catalog` · consumer group `catalog` · switch `Modules:Catalog:Enabled`

Menu items, sizes and prices; staff profiles and PIN sign-in (T14, [[src/Modules/Catalog/CoffeeShop.Catalog/Features/Staff/README|Staff]]). Store settings and tax configuration join in T17.

| Endpoint | Purpose |
|---|---|
| `GET /api/catalog/menu?availableOnly=` | list menu items |
| `GET /api/catalog/menu/{id}` | one menu item |
| `POST /api/catalog/menu` | create a menu item |
| `PUT /api/catalog/menu/{id}/availability?isAvailable=` | mark sold out / available (store from the token), publishes `MenuItemAvailabilityChanged` |
| `/api/catalog/staff/**` | roster, PIN sessions, staff management: see [[src/Modules/Catalog/CoffeeShop.Catalog/Features/Staff/README\|Staff]] |
| `GET /api/catalog/.well-known/staff-jwks.json` | anonymous; public keys that verify staff tokens |

The menu endpoints are still scaffold without roles; T16 rebuilds them with roles and audit (T15 adds default deny).

Query interface `ICatalogQueries`: `GetMenuItemAsync` (used by Ordering until T18); `GetMenuAsync`, `GetCurrentStoreAsync` (null until T17) and `GetStaffRosterAsync` (store of the request) for the host's POS bootstrap (T15). DTOs `MenuItemDto`, `StoreDto`, `StaffRosterEntryDto`.
Rebuilt in T16.

## Projects

| Project | Role |
|---|---|
| `CoffeeShop.Catalog` | implementation; everything `internal` except `CatalogModule` |
| `CoffeeShop.Catalog.Contracts` | public surface for other modules (BCL + Messaging.Abstractions only); `Events/CatalogEvents.cs`: `MenuItemChanged`, `PriceChanged`, `MenuItemAvailabilityChanged`, `RecipeChanged`, `StoreSettingsChanged`; topics `catalog.menu-events.v1`, `catalog.menu-snapshot.v1` |
| `CoffeeShop.Catalog.Tests` | unit: `SchemaTests`, `PinTests`; Integration (Docker): `StaffApiTests`, `PolicyMatrixTests` on `CatalogApp` (host with only Catalog, Postgres container, fake Entra) |

## Key files

| File | Role |
|---|---|
| `CatalogModule.cs` | module class, endpoints, publishes `MenuItemAvailabilityChanged` |
| `CatalogDbContext.cs` | `MenuItem`, `MenuItemSize`, `StaffMember` and `audit_log` (`HasAuditLog`) in schema `catalog` |
| `Features/Staff/` | staff profiles, PIN hashing and lockout, staff endpoints (T14) |
| `CatalogQueries.cs` | in-process `ICatalogQueries` implementation |
| `.Contracts/ICatalogQueries.cs` | `ICatalogQueries`, `MenuItemDto`, `MenuItemSizeDto` |

## Wiring

| | |
|---|---|
| Provides queries | `ICatalogQueries` |
| Requires queries | none |
| Consumes | none |
| Publishes | `MenuItemAvailabilityChanged` (the rest of the menu events from T16) |

References [[src/BuildingBlocks/CoffeeShop.Modularity/README|Modularity]], [[src/BuildingBlocks/CoffeeShop.Security/README|Security]] (calls `AddStaffTokens`, issues staff tokens) and [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]]. Related modules: [[src/Modules/Ordering/README|Ordering]]. Target design: [[docs/plan/tasks/T16-catalog-module|T16]]. Module rules: [[src/Modules/README|Modules]].

Test: `dotnet test --project src/Modules/Catalog/CoffeeShop.Catalog.Tests`
