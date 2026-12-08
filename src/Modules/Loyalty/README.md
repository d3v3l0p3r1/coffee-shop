---
tags:
  - type/module
  - module/loyalty
  - status/scaffold
  - phase/2
aliases:
  - Loyalty module
---

# Loyalty module

Schema `loyalty` · routes `/api/loyalty` · consumer group `loyalty` · switch `Modules:Loyalty:Enabled`

Customer points. Phase 2 (T36): **off by default** (`Modules:Loyalty:Enabled=false`). Moved from Cosmos DB to the `loyalty` Postgres schema in T04.

| Endpoint | Purpose |
|---|---|
| `GET /api/loyalty/{customerId}` | account and balance |
| `POST /api/loyalty/{customerId}/redeem` | redeem points |

Consumes `OrderCompleted` (consumer group `loyalty`). Config: `Modules:Loyalty:PointsPerCurrencyUnit` (default 1).

## Projects

| Project | Role |
|---|---|
| `CoffeeShop.Loyalty` | implementation; everything `internal` except `LoyaltyModule` |
| `CoffeeShop.Loyalty.Contracts` | public surface for other modules (BCL + Messaging.Abstractions only); `Events/PointsEvents.cs`: `PointsEarned`, `PointsReversed`, `RewardRedeemed` on `loyalty.points-events.v1` |
| `CoffeeShop.Loyalty.Tests` | unit tests: `SchemaTests` |

## Key files

| File | Role |
|---|---|
| `LoyaltyModule.cs` | module class (`EnabledByDefault = false`), endpoints |
| `LoyaltyDbContext.cs` | `LoyaltyAccount`, `PointsTransaction` |
| `OrderCompletedHandler.cs` | awards points; `LoyaltyOptions` |

## Wiring

| | |
|---|---|
| Provides queries | none |
| Requires queries | none |
| Consumes | `OrderCompleted` |
| Publishes | none |

References [[src/BuildingBlocks/CoffeeShop.Modularity/README|Modularity]] and [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]]. Related modules: [[src/Modules/Ordering/README|Ordering]]. Target design: [[docs/plan/tasks/T36-customer-identity-and-loyalty|T36]]. Module rules: [[src/Modules/README|Modules]].

Test: `dotnet test --project src/Modules/Loyalty/CoffeeShop.Loyalty.Tests`
