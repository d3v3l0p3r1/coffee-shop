---
tags:
  - type/module
  - module/barista
  - status/empty
  - phase/mvp
aliases:
  - Barista module
---

# Barista module

Schema `barista` · routes `/api/barista` and hub `/hubs/kds` (declared in `ExtraRoutePrefixes`, mapped in T19) · consumer group `barista` · switch `Modules:Barista:Enabled`

Ticket queue for the barista display (KDS). Empty until T19.

## Projects

| Project | Role |
|---|---|
| `CoffeeShop.Barista` | implementation; everything `internal` except `BaristaModule` |
| `CoffeeShop.Barista.Contracts` | public surface for other modules (BCL + Messaging.Abstractions only); `Events/TicketEvents.cs`: `OrderInProgress`, `OrderReady` on `barista.ticket-events.v1` |
| `CoffeeShop.Barista.Tests` | unit tests: `BaristaModuleTests` |

## Key files

| File | Role |
|---|---|
| `BaristaModule.cs` | module class only; no endpoints or handlers yet |

## Wiring

| | |
|---|---|
| Provides queries | none |
| Requires queries | none |
| Consumes | none yet (T19: `OrderPlaced`, `OrderCancelled`) |
| Publishes | none yet (T19: `OrderInProgress`, `OrderReady`) |

References [[src/BuildingBlocks/CoffeeShop.Modularity/README|Modularity]] and [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]]. Related modules: [[src/Modules/Ordering/README|Ordering]]. Target design: [[docs/plan/tasks/T19-barista-kds-module|T19]]. Module rules: [[src/Modules/README|Modules]].

Test: `dotnet test --project src/Modules/Barista/CoffeeShop.Barista.Tests`
