---
tags:
  - type/module
  - module/catalog
  - status/final
  - phase/mvp
aliases:
  - Catalog module
---

# Catalog module

Schema `catalog` · routes `/api/catalog` · consumer group `catalog` · switch `Modules:Catalog:Enabled`

Menu (categories, items, sizes, modifier groups, combos, allergens, recipes, availability, images; T16, [[src/Modules/Catalog/CoffeeShop.Catalog/Features/Menu/README|Menu]], [[src/Modules/Catalog/CoffeeShop.Catalog/Features/Images/README|Images]]); stores with sales tax and cash settings (T17, [[src/Modules/Catalog/CoffeeShop.Catalog/Features/Stores/README|Stores]]); staff profiles and PIN sign-in (T14, [[src/Modules/Catalog/CoffeeShop.Catalog/Features/Staff/README|Staff]]); the audit log read API for the back office (T22, [[src/Modules/Catalog/CoffeeShop.Catalog/Features/Audit/README|Audit]]).

| Endpoint | Role | Purpose |
|---|---|---|
| `GET /api/catalog/menu` | DeviceOrManager | menu of the caller's store (active categories, live items with availability, modifier groups); cached; `ETag` + `If-None-Match` → 304 |
| `GET /api/catalog/admin/items?categoryId=&includeDeleted=`, `GET …/items/{id}` | Manager | items with recipe, deleted state and version |
| `POST/PUT/DELETE /api/catalog/admin/items[/{id}]` | Manager | create (client `id` makes it idempotent), replace, soft delete (409 while part of a live combo) |
| `PATCH /api/catalog/admin/items/{id}/availability` | Cashier | `{ isAvailable, reason }`: the "86" from the POS |
| `PUT /api/catalog/admin/items/{id}/recipe` | Manager | full replace of recipe lines per size and of the effects of the item's modifier options |
| `POST /api/catalog/admin/items/{id}/image` | Manager | multipart `file`, JPEG/PNG/WebP ≤ 5 MB → WebP 800 px and 200 px; returns `{ url, thumbnailUrl }` |
| `GET/POST/PUT/DELETE /api/catalog/admin/categories[/{id}]` | Manager | delete deactivates (409 while it has live items) |
| `GET/POST/PUT/DELETE /api/catalog/admin/modifier-groups[/{id}]` | Manager | options keep their ids when sent back; delete removes the group from its items |
| `GET /api/catalog/images/{storeId}/{itemId}/{hash}[-200].webp` | anonymous | image, `Cache-Control: public, max-age=31536000, immutable` |
| `GET /api/catalog/stores/current` | any signed-in caller with a store | settings of the caller's store with today's business date, current tax rate, all rates and the rule table |
| `GET /api/catalog/stores`, `GET …/stores/{id}`, `POST …/stores`, `PUT …/stores/{id}` | Owner | list, read, create (idempotent by `id`), update settings |
| `POST /api/catalog/stores/{id}/tax-rates`, `DELETE …/tax-rates/{yyyy-MM-dd}` | Owner | add or change a future rate `{ rate, effectiveFrom }`, delete a future rate; today's and past rates → 409 |
| `PUT /api/catalog/stores/{id}/tax-rules` | Owner | replace the rule table; must be the complete category × mode matrix |
| `/api/catalog/staff/**` | see [[src/Modules/Catalog/CoffeeShop.Catalog/Features/Staff/README\|Staff]] | roster, PIN sessions, staff management |
| `GET /api/catalog/.well-known/staff-jwks.json` | anonymous | public keys that verify staff tokens |
| `GET /api/catalog/admin/audit` | Owner | the audit log, newest first, filters and cursor paging (see [[src/Modules/Catalog/CoffeeShop.Catalog/Features/Audit/README\|Audit]]) |

Every admin change is audited (`catalog.audit_log`, T14). Invalid input → 400 validation problem with a field error per rule (`sizes[1].price`).

Query interface `ICatalogQueries` (Ordering no longer uses it: it keeps its own menu copy since T18): `GetMenuAsync` (the cached `MenuDto` of `GET /menu`), `GetCurrentStoreAsync` (the caller's store, null when not configured) and `GetStaffRosterAsync` for the host's POS bootstrap (T15).

Configuration: `Catalog:SeedStore` (`Enabled` true, `Id` = the Manhattan store id `019b0000-0000-7000-8000-000000000001`, `OpensOn` 2026-01-01: the store `migrate` seeds if missing); `Storage:BlobEndpoint` (Bicep sets it; container `menu-images`, managed identity) or, outside Production, `Storage:LocalPath` (default: a temp folder).

## Projects

| Project | Role |
|---|---|
| `CoffeeShop.Catalog` | implementation; everything `internal` except `CatalogModule` |
| `CoffeeShop.Catalog.Contracts` | public surface for other modules (BCL + Messaging.Abstractions only); `ICatalogQueries` with `MenuDto` and friends; `Events/CatalogEvents.cs`: `MenuItemChanged`, `PriceChanged`, `MenuItemAvailabilityChanged`, `RecipeChanged`, `StoreSettingsChanged`; topics `catalog.menu-events.v1`, `catalog.menu-snapshot.v1` |
| `CoffeeShop.Catalog.Tests` | unit: `SchemaTests`, `PinTests`, `MenuValidatorTests`; Integration (Docker): `StaffApiTests`, `StoreApiTests` (seed, future and past rates, rule matrix, settings events, audit, roles), `MenuApiTests` (Latte end to end, validation, events and versions, snapshot rebuild, audit, images, store isolation), `AuditApiTests` (filters, paging, Owner only), `PolicyMatrixTests` (every endpoint × every caller) on `CatalogApp` (host with only Catalog, Postgres container, fake Entra, real outbox without relay) |

## Key files

| File | Role |
|---|---|
| `CatalogModule.cs` | module class: registrations, image store choice, endpoint mapping |
| `CatalogDbContext.cs` | menu tables (see Menu), `staff` and `audit_log` (`HasAuditLog`) in schema `catalog` |
| `Features/Menu/` | menu model, validation, admin and read API, events and snapshot, cache (T16) |
| `Features/Stores/` | stores, tax rates and rules, settings events, the Manhattan seed (T17) |
| `Features/Images/` | image resizing (SkiaSharp) and storage (Blob or folder) (T16) |
| `Features/Staff/` | staff profiles, PIN hashing and lockout, staff endpoints (T14) |
| `Features/Audit/` | `GET /api/catalog/admin/audit` for the back office (T22) |
| `CatalogQueries.cs` | in-process `ICatalogQueries` implementation |
| `.Contracts/ICatalogQueries.cs` | `ICatalogQueries`, `MenuDto`, `MenuCategoryDto`, `MenuEntryDto`, `MenuModifierGroupDto` |

## Wiring

| | |
|---|---|
| Provides queries | `ICatalogQueries` |
| Requires queries | none |
| Consumes | none (stock events from T29: `StockDepleted`, `StockAdjusted`) |
| Publishes | `MenuItemChanged`, `PriceChanged`, `MenuItemAvailabilityChanged`, `RecipeChanged`, `StoreSettingsChanged` on `catalog.menu-events.v1`; latest state on `catalog.menu-snapshot.v1` (`menu:{id}`, `recipe:{id}`, `store:{id}`, tombstones on item delete) |

References [[src/BuildingBlocks/CoffeeShop.Modularity/README|Modularity]], [[src/BuildingBlocks/CoffeeShop.Security/README|Security]] (calls `AddStaffTokens`, issues staff tokens) and [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]]. Related modules: [[src/Modules/Ordering/README|Ordering]]. Target design: [[docs/plan/tasks/T16-catalog-module|T16]]. Module rules: [[src/Modules/README|Modules]].

Test: `dotnet test --project src/Modules/Catalog/CoffeeShop.Catalog.Tests`
