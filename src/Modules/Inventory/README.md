---
tags:
  - type/module
  - module/inventory
  - status/scaffold
  - phase/2
aliases:
  - Inventory module
---

# Inventory module

Schema `inventory` · routes `/api/inventory` · consumer group `inventory` · switch `Modules:Inventory:Enabled`

Stock per store and recipes. Phase 2 (T29); scaffold code kept as a starting point.

| Endpoint | Purpose |
|---|---|
| `GET /api/inventory/{storeId}` | stock of a store |
| `GET /api/inventory/{storeId}/low` | items at or below reorder threshold |
| `POST /api/inventory/{storeId}/deliveries` | add a delivery |
| `PUT /api/inventory/recipes/{menuItemId}/{size}` | set a recipe |

Consumes `OrderCompleted` (consumer group `inventory`), publishes `StockLevelLow` to `inventory.stock-events.v1`.

## Projects

| Project | Role |
|---|---|
| `CoffeeShop.Inventory` | implementation; everything `internal` except `InventoryModule` |
| `CoffeeShop.Inventory.Contracts` | public surface for other modules (BCL + Messaging.Abstractions only); `Events/StockEvents.cs`: `StockLevelLow`, `StockAdjusted`, `StockDepleted` on `inventory.stock-events.v1` |
| `CoffeeShop.Inventory.Tests` | unit tests: `SchemaTests` |

## Key files

| File | Role |
|---|---|
| `InventoryModule.cs` | module class, endpoints |
| `InventoryDbContext.cs` | `StockItem`, `RecipeComponent`, `ProcessedOrder` (idempotency) |
| `OrderCompletedHandler.cs` | deducts stock by recipe, publishes `StockLevelLow` |

## Wiring

| | |
|---|---|
| Provides queries | none |
| Requires queries | none |
| Consumes | `OrderCompleted` |
| Publishes | `StockLevelLow` (`StockAdjusted`, `StockDepleted` from T29) |

References [[src/BuildingBlocks/CoffeeShop.Modularity/README|Modularity]] and [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]]. Related modules: [[src/Modules/Ordering/README|Ordering]], [[src/Modules/Catalog/README|Catalog]]. Target design: [[docs/plan/tasks/T29-inventory-basic|T29]]. Module rules: [[src/Modules/README|Modules]].

Test: `dotnet test --project src/Modules/Inventory/CoffeeShop.Inventory.Tests`
