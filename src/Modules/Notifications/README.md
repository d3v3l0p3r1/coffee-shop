---
tags:
  - type/module
  - module/notifications
  - status/empty
  - phase/2
aliases:
  - Notifications module
---

# Notifications module

Schema `notifications` · routes `/api/notifications` · consumer group `notifications` · switch `Modules:Notifications:Enabled`

Email, SMS and push messages. Phase 2 (T38): **off by default**. Empty until then.

## Projects

| Project | Role |
|---|---|
| `CoffeeShop.Notifications` | implementation; everything `internal` except `NotificationsModule` |
| `CoffeeShop.Notifications.Contracts` | public surface for other modules (BCL + Messaging.Abstractions only) |
| `CoffeeShop.Notifications.Tests` | unit tests: `NotificationsModuleTests` |

## Key files

| File | Role |
|---|---|
| `NotificationsModule.cs` | module class only (`EnabledByDefault = false`) |

## Wiring

| | |
|---|---|
| Provides queries | none |
| Requires queries | none |
| Consumes | none yet |
| Publishes | none |

References [[src/BuildingBlocks/CoffeeShop.Modularity/README|Modularity]] and [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]]. Related modules: [[src/Modules/Barista/README|Barista]], [[src/Modules/Payments/README|Payments]]. Target design: [[docs/plan/tasks/T38-notifications-module|T38]]. Module rules: [[src/Modules/README|Modules]].

Test: `dotnet test --project src/Modules/Notifications/CoffeeShop.Notifications.Tests`
