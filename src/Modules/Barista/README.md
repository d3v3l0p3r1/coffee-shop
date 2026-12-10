---
tags:
  - type/module
  - module/barista
  - status/final
  - phase/mvp
aliases:
  - Barista module
---

# Barista module

Schema `barista` · routes `/api/barista` and hub `/hubs/kds` · consumer group `barista` · switch `Modules:Barista:Enabled`

Tickets for the barista display (KDS), task [[docs/plan/tasks/T19-barista-kds-module|T19]]: a paid order becomes a ticket, baristas move it through In progress and Ready, the rest of the system hears about it through `OrderInProgress` and `OrderReady`, and displays get every change over SignalR. The KDS UI is `/kds` in [[src/Web/CoffeeShop.Pos/README|Pos]] (T21). Details: [[src/Modules/Barista/CoffeeShop.Barista/Features/Tickets/README|Tickets]].

## Projects

| Project | Role |
|---|---|
| `CoffeeShop.Barista` | implementation; everything `internal` except `BaristaModule` |
| `CoffeeShop.Barista.Contracts` | public surface for other modules (BCL + Messaging.Abstractions only); `Events/TicketEvents.cs`: `OrderInProgress`, `OrderReady` on `barista.ticket-events.v1` |
| `CoffeeShop.Barista.Tests` | `BaristaModuleTests` (unit); `TicketTests`, `KdsHubTests` (integration: `BaristaApp` fixture with Postgres in a container, fake Entra, no Kafka, SignalR test client) |

## Key files

| File | Role |
|---|---|
| `BaristaModule.cs` | DbContext with the hub notification interceptor, consumer (`OrderPlaced`, `OrderCancelled`), `TicketDesk`, `TicketNotifications`, `BaristaMetrics`, `TicketHousekeeping`, SignalR; maps the ticket API and `/hubs/kds` |
| `BaristaOptions.cs` | section `Barista` (below) |
| `Persistence/BaristaDbContext.cs` | table `tickets`; migration `Tickets` |
| `Features/Tickets/` | model, handlers, endpoints, hub, housekeeping, metrics |

## API

| Method | Path | Policy | Effect |
|---|---|---|---|
| GET | `/api/barista/tickets?status=active&station=` | `Kitchen` | New, InProgress, Ready from the last 2 min, Cancelled from the last 30 s; oldest first; `station` = `Bar` or `Food` (case-insensitive) keeps tickets with a line there |
| GET | `/api/barista/tickets?status=recent&station=` | `Kitchen` | the recall list: Ready and Done tickets made ready in the last `RecallWindow`, newest first, at most 50 |
| POST | `/api/barista/tickets/{id}/start` | `Kitchen` | New → InProgress, publishes `OrderInProgress`; a repeat is 200 without an event |
| POST | `/api/barista/tickets/{id}/ready` | `Kitchen` | New/InProgress → Ready, publishes `OrderReady`; a repeat is 200 without an event |
| POST | `/api/barista/tickets/{id}/undo` | `Kitchen` | reverts the last start/ready within 10 s while its event is still in the outbox (the row is deleted); else 409 |
| POST | `/api/barista/tickets/{id}/recall` | `Kitchen` | Ready/Done → Ready again for 2 min, no event |
| Hub | `/hubs/kds` | `Kitchen` | group `store:{storeId}`; `TicketCreated`, `TicketUpdated`, `TicketCancelled`, `TicketRemoved` with the ticket DTO; keep-alive every 5 s so displays notice a dead line within 15 s |

`Kitchen` = Barista, Manager, Owner, KdsDevice ([[src/BuildingBlocks/CoffeeShop.Security/README|Security]]). The staff id on events comes from the staff token switched in on the KDS device.

## Configuration

| Key | Default | |
|---|---|---|
| `Barista:ReadyToDone` | `00:02:00` | Ready → Done (leaves the display) |
| `Barista:UndoWindow` | `00:00:10` | |
| `Barista:CancelledVisible` | `00:00:30` | cancelled tickets stay in the list, struck through |
| `Barista:RecallWindow` | `00:30:00` | tickets made ready in this window are in the recall list |
| `Barista:Retention` | `7.00:00:00` | tickets are deleted after this |
| `Barista:HousekeepingInterval` | `00:00:15` | |

## Wiring

| | |
|---|---|
| Provides queries | none |
| Requires queries | none |
| Consumes | `OrderPlaced`, `OrderCancelled` (`ordering.order-events.v1`) |
| Publishes | `OrderInProgress`, `OrderReady` on `barista.ticket-events.v1`, key = order id |
| Metrics | meter `CoffeeShop.Barista`: `barista.order_to_ready_seconds`, `barista.wait_to_start_seconds` (tag `station`); each Ready is also logged with `OrderToReadySeconds`, because Azure Monitor keeps no histogram buckets: the T31 workbook's p50/p95 come from those logs |

The host runs one replica in the MVP: the hub has no backplane yet (T40).

References [[src/BuildingBlocks/CoffeeShop.Modularity/README|Modularity]], [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]], [[src/BuildingBlocks/CoffeeShop.Persistence/README|Persistence]] and [[src/BuildingBlocks/CoffeeShop.Security/README|Security]]. Related modules: [[src/Modules/Ordering/README|Ordering]]. Module rules: [[src/Modules/README|Modules]].

Test: `dotnet test --project src/Modules/Barista/CoffeeShop.Barista.Tests` (integration tests need Docker)
