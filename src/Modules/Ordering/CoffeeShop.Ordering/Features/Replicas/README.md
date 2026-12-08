---
tags:
  - type/feature
  - module/ordering
  - status/final
  - phase/mvp
aliases:
  - Ordering replicas
---

# Ordering · Replicas

Ordering's own copy of the menu and the store settings (task [[docs/plan/tasks/T18-ordering-module|T18]], plan §5: no synchronous call into Catalog when pricing). Part of [[src/Modules/Ordering/README|Ordering]]; used by [[src/Modules/Ordering/CoffeeShop.Ordering/Features/Orders/README|Orders]].

| Table | Type | Notes |
|---|---|---|
| `menu_item_replicas` | `MenuItemReplica` | pk `(store_id, menu_item_id)`, `version`, `payload jsonb` (the full `MenuItemChanged`), `is_available`, `is_deleted` |
| `store_replicas` | `StoreReplica` | pk `store_id`, `version`, `payload jsonb` (the full `StoreSettingsChanged`: time zone, business day start, tax rates and rules, cash rounding) |

- **Live:** `MenuItemChangedHandler`, `MenuItemAvailabilityChangedHandler` and `StoreSettingsChangedHandler` (consumer group `ordering`, topic `catalog.menu-events.v1`). `ReplicaStore` writes with one SQL upsert that applies a version only if it is newer, so duplicates, late events and the bootstrap running at the same time are harmless.
- **Bootstrap:** `ReplicaBootstrap` (hosted service) reads `catalog.menu-snapshot.v1` through `ISnapshotReader` when both tables are empty (first start, new database). `menu:{id}` → item, tombstone → deleted, `store:{id}` → store, `recipe:{id}` ignored. Retries with back-off (1 s doubling to 30 s) until it succeeds; `ReplicaReadiness` then turns the `ordering-replicas` readiness check healthy and the order endpoints stop answering 503. `Ordering:BootstrapFromSnapshot=false` skips it.

| File | Role |
|---|---|
| `ReplicaModel.cs` | the two entities |
| `ReplicaStore.cs` | version-checked writes and reads |
| `ReplicaHandlers.cs` | the three event handlers |
| `ReplicaBootstrap.cs` | `ReplicaBootstrap`, `ReplicaReadiness`, `ReplicaHealthCheck` |
