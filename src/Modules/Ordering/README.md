---
tags:
  - type/module
  - module/ordering
  - status/scaffold
  - phase/mvp
aliases:
  - Ordering module
---

# Ordering module

Schema `ordering` · routes `/api/ordering` · consumer group `ordering` · switch `Modules:Ordering:Enabled`

Order lifecycle and pricing.

| Endpoint | Purpose |
|---|---|
| `GET /api/ordering/orders/{id}` | one order |
| `POST /api/ordering/orders` | place an order (prices from `ICatalogQueries`), publishes `OrderCreated` |
| `/hubs/orders` | SignalR hub, declared in `ExtraRoutePrefixes`; mapped in T18 |
| `POST /api/ordering/orders/{id}/status` | Paid → Preparing → Ready → Completed, publishes `OrderCompleted` |

Consumes `PaymentSucceeded` → order Paid, publishes `OrderPlaced` (consumer group `ordering`). A declined card leaves the order pending.
Publishes to `ordering.order-events.v1`: `OrderCreated`, `OrderPlaced`, `OrderCancelled` (T18), `OrderCompleted`. Contracts: `CoffeeShop.Ordering.Contracts` (also the shared `OrderLine` and enums).
The scaffold's barista queue endpoint moved out: the Barista module (T19) owns the queue. Rebuilt in T18.

## Projects

| Project | Role |
|---|---|
| `CoffeeShop.Ordering` | implementation; everything `internal` except `OrderingModule` |
| `CoffeeShop.Ordering.Contracts` | public surface for other modules (BCL + Messaging.Abstractions only); `Events/OrderEvents.cs`: `OrderCreated`, `OrderPlaced`, `OrderCancelled`, `OrderCompleted` on `ordering.order-events.v1`; `SharedTypes.cs`: `OrderLine` and the shared enums |
| `CoffeeShop.Ordering.Tests` | unit tests: `OrderTests` (status steps, totals, UUIDv7 ids), `SchemaTests` |

## Key files

| File | Role |
|---|---|
| `OrderingModule.cs` | module class, endpoints, publishes `OrderCreated` / `OrderCompleted` |
| `Order.cs` | `Order`, `OrderItem`, `OrderStatus` (Placed → Paid → Preparing → Ready → Completed, or Cancelled), `OrderingDbContext` |
| `PaymentHandlers.cs` | `PaymentSucceededHandler`: marks the order Paid, publishes `OrderPlaced` |

## Wiring

| | |
|---|---|
| Provides queries | none |
| Requires queries | `ICatalogQueries` ([[src/Modules/Catalog/README\|Catalog]]) |
| Consumes | `PaymentSucceeded` |
| Publishes | `OrderCreated`, `OrderPlaced`, `OrderCompleted` |

References [[src/BuildingBlocks/CoffeeShop.Modularity/README|Modularity]] and [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]]. Related modules: [[src/Modules/Catalog/README|Catalog]], [[src/Modules/Payments/README|Payments]], [[src/Modules/Barista/README|Barista]]. Target design: [[docs/plan/tasks/T18-ordering-module|T18]]. Module rules: [[src/Modules/README|Modules]].

Test: `dotnet test --project src/Modules/Ordering/CoffeeShop.Ordering.Tests`
