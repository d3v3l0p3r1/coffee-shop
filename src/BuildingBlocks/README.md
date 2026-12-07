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
| `CoffeeShop.Messaging` | [[src/BuildingBlocks/CoffeeShop.Messaging/README\|Messaging]] | Kafka producer, one consumer per module with retry topic and DLQ, Entra ID auth, telemetry, DLQ replay | T08 done; outbox/inbox in T09 |
| `CoffeeShop.Persistence` | [[src/BuildingBlocks/CoffeeShop.Persistence/README\|Persistence]] | EF Core base `DbContext`, `Money`, migration runner | final shape (T06) |

Rule: building blocks never reference a module.
