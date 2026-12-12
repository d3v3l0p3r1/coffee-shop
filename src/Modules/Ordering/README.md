---
tags:
  - type/module
  - module/ordering
  - status/final
  - phase/mvp
aliases:
  - Ordering module
---

# Ordering module

Schema `ordering` · routes `/api/ordering` and `/hubs/orders` · consumer group `ordering` · switch `Modules:Ordering:Enabled`

Owns the order (task [[docs/plan/tasks/T18-ordering-module|T18]]): prices orders from its own copy of the menu and store settings, computes NY sales tax per line, runs the order state machine from events and pushes live status to POS screens. Two features:

| Feature | Note | What |
|---|---|---|
| Orders | [[src/Modules/Ordering/CoffeeShop.Ordering/Features/Orders/README\|Orders]] | model, `OrderCalculator`, API, state handlers, sweeper, SignalR hub |
| Replicas | [[src/Modules/Ordering/CoffeeShop.Ordering/Features/Replicas/README\|Replicas]] | menu and store copy from `catalog.menu-events.v1`, bootstrapped from `catalog.menu-snapshot.v1` |

## Endpoints

| Method | Path | Policy | Notes |
|---|---|---|---|
| POST | `/api/ordering/orders/quote` | `Cashier` | same body as create; priced lines and totals; stores nothing |
| POST | `/api/ordering/orders` | `Cashier` | create `Pending`, publishes `OrderCreated`; idempotent on `orderId` (same body 200, other body 409); discounts and `recordedAt` (paper slip, ≤ 72 h) need a manager or override token; `loyaltyRedemptionId` (T36) applies a reserved loyalty reward without a manager |
| GET | `/api/ordering/orders/{id}` | `Staff` | one order with lines |
| GET | `/api/ordering/orders?businessDate=&status=&number=&cursor=&limit=` | `Cashier` | today's business date by default, newest first, `nextCursor` |
| POST | `/api/ordering/orders/{id}/cancel` | `Cashier` | `{ reason }` (`CancelledByStaff`, `CancelledByCustomer`); a Paid/InProgress order needs a manager or override token; Completed → 409 |
| hub | `/hubs/orders` | `DeviceOrManager` | group `store:{storeId}`, messages `OrderStatusChanged { orderId, orderNumber, status, at }` and `MenuChanged { storeId, at }` (menu or store copy updated: reload the menu) |

Errors: 400 validation problem (field per problem), 409 `unavailableItems[]` (item, option or combo component sold out or gone), 409 when the store's settings or tax rate have not arrived, 503 while the replicas bootstrap.

## Wiring

| | |
|---|---|
| Provides queries | none |
| Requires queries | none (the menu comes over Kafka); uses `ILoyaltyQueries` when Loyalty is on (optional, T36) |
| Consumes | `MenuItemChanged`, `MenuItemAvailabilityChanged`, `StoreSettingsChanged` (Catalog); `PaymentSucceeded` (Payments); `OrderInProgress`, `OrderReady` (Barista) |
| Publishes | `OrderCreated`, `OrderPlaced`, `OrderCancelled`, `OrderCompleted` on `ordering.order-events.v1` |
| Readiness | health check `ordering-replicas` (tag `ready`) |
| Metrics | meter `CoffeeShop.Ordering`: `ordering.orders_created` (tag `channel`), once per stored order, not per replay (T31 dashboard) |

`PaymentFailed` needs no handler: the order stays Pending (the POS retries or takes cash) until it is paid, cancelled or times out.

## Configuration (section `Ordering`)

| Key | Default | Notes |
|---|---|---|
| `PendingTimeout` | `00:15:00` | unpaid orders are cancelled with `PaymentTimeout` (paper slips excepted) |
| `SweepInterval` | `00:01:00` | how often the sweeper runs |
| `TicketLabelRetention` | `2.00:00:00` | `ticket_label` (a name on the cup) is erased after this |
| `PaperSlipWindow` | `3.00:00:00` | how far back `recordedAt` may go |
| `BootstrapFromSnapshot` | `true` | read the snapshot topic when the replicas are empty |

## Projects

| Project | Role |
|---|---|
| `CoffeeShop.Ordering` | implementation; everything `internal` except `OrderingModule` |
| `CoffeeShop.Ordering.Contracts` | public surface for other modules (BCL + Messaging.Abstractions only); `Events/OrderEvents.cs`: `OrderCreated`, `OrderPlaced` (with `CustomerId` since T19, for Barista's `OrderReady`), `OrderCancelled`, `OrderCompleted` on `ordering.order-events.v1`; `SharedTypes.cs`: `OrderLine` and the shared enums |
| `CoffeeShop.Ordering.Tests` | `OrderCalculatorTests` (worked examples, tax matrix, combos, discounts, rounding, rates by date), `OrderStateTests` (state table), `SchemaTests`; integration (Docker): `OrderApiTests` (API and the orders-created metric, bootstrap, replicas, handlers with duplicates and out-of-order events, sweeper, fake clock), `LoyaltyRedemptionTests` (rewards through a fake `ILoyaltyQueries`), `OrderHubTests` (SignalR client within 1 s) on `OrderingApp` (Postgres container, fake clock, fake snapshot, consumers off) |

## Key files

| File | Role |
|---|---|
| `OrderingModule.cs` | module class: DbContext, consumer, hosted services, SignalR, endpoints |
| `OrderingOptions.cs` | section `Ordering` |
| `Persistence/OrderingDbContext.cs` | tables `orders`, `order_lines`, `order_payments`, `order_number_counters`, `menu_item_replicas`, `store_replicas`; migration `OrderLifecycle` replaces the T13 scaffold tables; `LoyaltyRedemption` adds `orders.loyalty_redemption_id` (T36) |

References [[src/BuildingBlocks/CoffeeShop.Modularity/README|Modularity]], [[src/BuildingBlocks/CoffeeShop.Persistence/README|Persistence]], [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]] and [[src/BuildingBlocks/CoffeeShop.Security/README|Security]]. Related modules: [[src/Modules/Catalog/README|Catalog]], [[src/Modules/Payments/README|Payments]], [[src/Modules/Barista/README|Barista]], [[src/Modules/Loyalty/README|Loyalty]]. Module rules: [[src/Modules/README|Modules]].

Test: `dotnet test --project src/Modules/Ordering/CoffeeShop.Ordering.Tests` (integration tests need Docker).
