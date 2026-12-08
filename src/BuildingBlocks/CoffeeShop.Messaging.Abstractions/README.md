---
tags:
  - type/project
  - layer/building-block
  - status/final
aliases:
  - Messaging.Abstractions
  - Event envelope
---

# CoffeeShop.Messaging.Abstractions

The event envelope and base types that every module's `.Contracts` project references (T07). No Kafka dependency, so contracts stay light. Part of [[src/BuildingBlocks/README|BuildingBlocks]]; used by [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]] and every `CoffeeShop.<Name>.Contracts` in [[src/Modules/README|Modules]].

| File | Content |
|---|---|
| `IntegrationEvent.cs` | Base record `IntegrationEvent` (`StoreId` required, `OccurredAt` UTC). `[EventType("coffeeshop.<module>.<Event>.v1", Topic = ...)]` names the `ce_type` and the Kafka topic of an event. |
| `EventHeaders.cs` | CloudEvents binary-mode header names (`ce_id`, `ce_type`, `ce_source`, `ce_time`, `ce_subject`), `traceparent`, `store-id`, `correlation-id`, `causation-id` |
| `EventSerialization.cs` | Shared `JsonSerializerOptions`: camelCase, enums as strings, unknown fields skipped |
| `EventTypeRegistry` | `ce_type` ↔ CLR type map built by reflection; `Describe(Type)` returns the attribute and throws when it is missing; duplicate `ce_type`s fail |

Events live in their producer's `.Contracts` (`Events/*.cs`); the catalogue is in [[docs/plan/tasks/T07-event-contracts|T07]]. Schema snapshots and compatibility checks: [[tests/Contracts/README|contract tests]].
