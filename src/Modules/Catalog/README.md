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

Menu items, sizes and prices. Store settings and tax configuration join in T17.

| Endpoint | Purpose |
|---|---|
| `GET /api/catalog/menu?availableOnly=` | list menu items |
| `GET /api/catalog/menu/{id}` | one menu item |
| `POST /api/catalog/menu` | create a menu item |
| `PUT /api/catalog/menu/{id}/availability?isAvailable=` | mark sold out / available (header `X-Store-Id` until T14), publishes `MenuItemAvailabilityChanged` |

Query interface: `ICatalogQueries.GetMenuItemAsync` (used by Ordering until T18).
Rebuilt in T16.

## Projects

| Project | Role |
|---|---|
| `CoffeeShop.Catalog` | implementation; everything `internal` except `CatalogModule` |
| `CoffeeShop.Catalog.Contracts` | public surface for other modules (BCL + Messaging.Abstractions only); `Events/CatalogEvents.cs`: `MenuItemChanged`, `PriceChanged`, `MenuItemAvailabilityChanged`, `RecipeChanged`, `StoreSettingsChanged`; topics `catalog.menu-events.v1`, `catalog.menu-snapshot.v1` |
| `CoffeeShop.Catalog.Tests` | unit tests: `SchemaTests` |

## Key files

| File | Role |
|---|---|
| `CatalogModule.cs` | module class, endpoints, publishes `MenuItemAvailabilityChanged` |
| `CatalogDbContext.cs` | `MenuItem`, `MenuItemSize` in schema `catalog` |
| `CatalogQueries.cs` | in-process `ICatalogQueries` implementation |
| `.Contracts/ICatalogQueries.cs` | `ICatalogQueries`, `MenuItemDto`, `MenuItemSizeDto` |

## Wiring

| | |
|---|---|
| Provides queries | `ICatalogQueries` |
| Requires queries | none |
| Consumes | none |
| Publishes | `MenuItemAvailabilityChanged` (the rest of the menu events from T16) |

References [[src/BuildingBlocks/CoffeeShop.Modularity/README|Modularity]] and [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]]. Related modules: [[src/Modules/Ordering/README|Ordering]]. Target design: [[docs/plan/tasks/T16-catalog-module|T16]]. Module rules: [[src/Modules/README|Modules]].

Test: `dotnet test --project src/Modules/Catalog/CoffeeShop.Catalog.Tests`
