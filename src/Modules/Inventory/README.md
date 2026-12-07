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
