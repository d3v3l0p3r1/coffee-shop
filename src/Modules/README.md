---
tags:
  - type/folder
  - type/module
aliases:
  - Modules
---

# Modules

Business modules of the monolith. Each one is a future microservice (plan §3, [[docs/plan/tasks/T44-extract-module-to-microservice|T44]]). Part of [[src/README|src]].

| Module | Note | Phase | Default | Status | Rebuilt in |
|---|---|---|---|---|---|
| Catalog | [[src/Modules/Catalog/README\|Catalog]] | MVP | on | done (menu, stores, staff); stock handlers in T29 | T29 |
| Ordering | [[src/Modules/Ordering/README\|Ordering]] | MVP | on | done (menu copy, pricing and tax, state machine, hub); online channel in T37 | T37 |
| Payments | [[src/Modules/Payments/README\|Payments]] | MVP | on | card payments (Stripe Terminal or fake PSP, T23), cash and drawer (T24), refunds (T25) | T23–T25 |
| Barista | [[src/Modules/Barista/README\|Barista]] | MVP | on | done (tickets, KDS hub, SLA metrics); KDS UI in T21 | T21 |
| Inventory | [[src/Modules/Inventory/README\|Inventory]] | 2 | on | scaffold | T29 |
| Loyalty | [[src/Modules/Loyalty/README\|Loyalty]] | 2 | **off** | done (customer profiles, points, rewards, export and erasure); customer UI in T37 | T37 |
| Notifications | [[src/Modules/Notifications/README\|Notifications]] | 2 | **off** | empty | T38 |

## Event flow today

```mermaid
flowchart LR
    Catalog -- MenuItemChanged, StoreSettingsChanged, snapshot --> Ordering
    Ordering -- OrderCreated --> Payments
    Payments -- PaymentSucceeded --> Ordering
    Ordering -- OrderPlaced, OrderCancelled --> Barista
    Ordering -- OrderCompleted --> Inventory
    Ordering -- OrderCompleted, OrderCreated, OrderPlaced, OrderCancelled --> Loyalty
    Payments -- RefundIssued --> Loyalty
    Loyalty -. PointsEarned, PointsReversed, RewardRedeemed .-> none2[no consumer yet]
    Inventory -. StockLevelLow .-> none1[no consumer yet]
    Barista -- OrderInProgress, OrderReady --> Ordering
```

## Layout of every module

```
<Name>/
  README.md                     this module's note
  CoffeeShop.<Name>/            implementation; only <Name>Module is public
  CoffeeShop.<Name>.Contracts/  events, query interfaces, DTOs (BCL + Messaging.Abstractions)
  CoffeeShop.<Name>.Tests/      xUnit v3; sees the implementation's internals
```

The module class implements `IModule` from [[src/BuildingBlocks/CoffeeShop.Modularity/README|Modularity]] with `public const string Name = "<lower-case>"`; the name is the Postgres schema, consumer group, `/api/<name>` route prefix and `Modules:<Name>:Enabled` switch.

## Rules (enforced by [[tests/Architecture/README|architecture tests]])

1. Reference only BuildingBlocks and other modules' `.Contracts`.
2. `.Contracts` reference only the BCL, `CoffeeShop.Messaging.Abstractions` and other `.Contracts`.
3. The host uses a module only through its module class.
4. Every entity of a module `DbContext` is in the module's schema; no cross-schema joins or foreign keys.
5. The module class is the only public type of the implementation project.
6. A module never consumes its own events.

State changes between modules go through Kafka events. Publish with `IEventPublisher.Publish` before `SaveChangesAsync`, so the change and the event commit together (outbox). Handlers run inside the inbox transaction, so a redelivered message has its effect once; each handler needs a `HandlerHarness.DeliverTwiceAsync` test ([[src/BuildingBlocks/CoffeeShop.Messaging.Testing/README|Messaging.Testing]]).

## Add a module

Use the [[templates/README|module template]]: `dotnet new install ./templates/module`, then `cd src/Modules && dotnet new coffeeshop-module -n Bakery`. Add the three projects to `CoffeeShop.slnx`, register the module in the [[src/Host/CoffeeShop.Host/README|host]], and fill in its `README.md` note with frontmatter.
