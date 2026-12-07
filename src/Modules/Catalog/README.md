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
