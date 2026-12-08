---
tags:
  - type/folder
  - layer/building-block
aliases:
  - BuildingBlocks
---

# BuildingBlocks

Shared, module-agnostic infrastructure that modules and the host reference. Changes here need the owner's review (CODEOWNERS). Part of [[src/README|src]].

| Project | Note | Role | Status |
|---|---|---|---|
| `CoffeeShop.Modularity` | [[src/BuildingBlocks/CoffeeShop.Modularity/README\|Modularity]] | `IModule`, `AddModules` / `MapModules`, module switches | final shape (T05) |
| `CoffeeShop.Messaging.Abstractions` | [[src/BuildingBlocks/CoffeeShop.Messaging.Abstractions/README\|Messaging.Abstractions]] | `IntegrationEvent`, `[EventType]`, CloudEvents headers, JSON options, `EventTypeRegistry` | final shape (T07) |
| `CoffeeShop.Messaging` | [[src/BuildingBlocks/CoffeeShop.Messaging/README\|Messaging]] | Kafka producer, one consumer per module with retry topic and DLQ, Entra ID auth, telemetry, DLQ replay, transactional outbox and idempotent inbox | final shape (T08, T09) |
| `CoffeeShop.Messaging.Testing` | [[src/BuildingBlocks/CoffeeShop.Messaging.Testing/README\|Messaging.Testing]] | outbox assertions, `HandlerHarness.DeliverTwiceAsync` (test projects only) | final shape (T09) |
| `CoffeeShop.Persistence` | [[src/BuildingBlocks/CoffeeShop.Persistence/README\|Persistence]] | EF Core base `DbContext`, `Money`, migration runner, `audit_log` | final shape (T06, audit T14) |
| `CoffeeShop.Security` | [[src/BuildingBlocks/CoffeeShop.Security/README\|Security]] | Entra + staff token authentication, `ICurrentUser`, role policies, manager override, staff token signing (Key Vault) | final shape (T14) |
| `CoffeeShop.Security.Testing` | [[src/BuildingBlocks/CoffeeShop.Security.Testing/README\|Security.Testing]] | fake Entra issuer and `TestCaller` (test projects only) | final shape (T14) |

Rule: building blocks never reference a module.
