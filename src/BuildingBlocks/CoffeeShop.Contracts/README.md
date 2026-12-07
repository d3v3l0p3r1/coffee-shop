---
tags:
  - type/project
  - layer/building-block
  - status/scaffold
aliases:
  - Contracts (shared)
---

# CoffeeShop.Contracts

**Scaffold** shared event contracts. T07 moves each event into its owning module's `CoffeeShop.<Name>.Contracts` project and adds the envelope; see the event catalogue in [[docs/plan/tasks/T07-event-contracts|T07]]. Part of [[src/BuildingBlocks/README|BuildingBlocks]]. No dependencies (BCL only).

| File | Content |
|---|---|
| `IntegrationEvent.cs` | Base record: `EventId` (Guid), `OccurredAt` (UTC) |
| `TopicAttribute.cs` | `[Topic("name")]` names the Kafka topic of an event |
| `Events.cs` | `OrderPlaced`, `OrderCompleted`, `PaymentCompleted`, `PaymentFailed`, `StockLow`, `MenuItemChanged`, `OrderLine`, and the `Topics` constants |

Used by [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]] and the scaffold modules in [[src/Modules/README|Modules]].
