---
tags:
  - type/module
  - module/catalog
  - status/in-progress
  - phase/mvp
aliases:
  - Catalog module
---

# Catalog module

Schema `catalog` · routes `/api/catalog` · consumer group `catalog` · switch `Modules:Catalog:Enabled`

Menu (categories, items, sizes, modifier groups, combos, allergens, recipes, availability, images; T16, [[src/Modules/Catalog/CoffeeShop.Catalog/Features/Menu/README|Menu]], [[src/Modules/Catalog/CoffeeShop.Catalog/Features/Images/README|Images]]); staff profiles and PIN sign-in (T14, [[src/Modules/Catalog/CoffeeShop.Catalog/Features/Staff/README|Staff]]). Store settings and tax configuration join in T17.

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
| `/api/catalog/staff/**` | see [[src/Modules/Catalog/CoffeeShop.Catalog/Features/Staff/README\|Staff]] | roster, PIN sessions, staff management |
| `GET /api/catalog/.well-known/staff-jwks.json` | anonymous | public keys that verify staff tokens |

Every admin change is audited (`catalog.audit_log`, T14). Invalid input → 400 validation problem with a field error per rule (`sizes[1].price`).

Query interface `ICatalogQueries`: `GetMenuItemAsync` (used by Ordering until T18; live items of the caller's store); `GetMenuAsync` (the cached `MenuDto` of `GET /menu`), `GetCurrentStoreAsync` (null until T17) and `GetStaffRosterAsync` for the host's POS bootstrap (T15).

Configuration: `Storage:BlobEndpoint` (Bicep sets it; container `menu-images`, managed identity) or, outside Production, `Storage:LocalPath` (default: a temp folder).

## Projects

| Project | Role |
|---|---|
| `CoffeeShop.Catalog` | implementation; everything `internal` except `CatalogModule` |
| `CoffeeShop.Catalog.Contracts` | public surface for other modules (BCL + Messaging.Abstractions only); `ICatalogQueries` with `MenuDto` and friends; `Events/CatalogEvents.cs`: `MenuItemChanged`, `PriceChanged`, `MenuItemAvailabilityChanged`, `RecipeChanged`, `StoreSettingsChanged`; topics `catalog.menu-events.v1`, `catalog.menu-snapshot.v1` |
| `CoffeeShop.Catalog.Tests` | unit: `SchemaTests`, `PinTests`, `MenuValidatorTests`; Integration (Docker): `StaffApiTests`, `MenuApiTests` (Latte end to end, validation, events and versions, snapshot rebuild, audit, images, store isolation), `PolicyMatrixTests` (every endpoint × every caller) on `CatalogApp` (host with only Catalog, Postgres container, fake Entra, real outbox without relay) |

## Key files

| File | Role |
|---|---|
| `CatalogModule.cs` | module class: registrations, image store choice, endpoint mapping |
| `CatalogDbContext.cs` | menu tables (see Menu), `staff` and `audit_log` (`HasAuditLog`) in schema `catalog` |
| `Features/Menu/` | menu model, validation, admin and read API, events and snapshot, cache (T16) |
| `Features/Images/` | image resizing (SkiaSharp) and storage (Blob or folder) (T16) |
| `Features/Staff/` | staff profiles, PIN hashing and lockout, staff endpoints (T14) |
| `CatalogQueries.cs` | in-process `ICatalogQueries` implementation |
| `.Contracts/ICatalogQueries.cs` | `ICatalogQueries`, `MenuDto`, `MenuCategoryDto`, `MenuEntryDto`, `MenuModifierGroupDto`, `MenuItemDto` |

## Wiring

| | |
|---|---|
| Provides queries | `ICatalogQueries` |
| Requires queries | none |
| Consumes | none (stock events from T29: `StockDepleted`, `StockAdjusted`) |
| Publishes | `MenuItemChanged`, `PriceChanged`, `MenuItemAvailabilityChanged`, `RecipeChanged` on `catalog.menu-events.v1`; latest state on `catalog.menu-snapshot.v1` (`menu:{id}`, `recipe:{id}`, tombstones on delete) |

References [[src/BuildingBlocks/CoffeeShop.Modularity/README|Modularity]], [[src/BuildingBlocks/CoffeeShop.Security/README|Security]] (calls `AddStaffTokens`, issues staff tokens) and [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]]. Related modules: [[src/Modules/Ordering/README|Ordering]]. Target design: [[docs/plan/tasks/T16-catalog-module|T16]]. Module rules: [[src/Modules/README|Modules]].

Test: `dotnet test --project src/Modules/Catalog/CoffeeShop.Catalog.Tests`
