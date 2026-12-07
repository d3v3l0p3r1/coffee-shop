---
tags:
  - type/project
  - layer/building-block
  - status/scaffold
aliases:
  - Messaging
---

# CoffeeShop.Messaging

Thin wrapper over `Confluent.Kafka` (decision D6). **Scaffold**: the module consumer host arrives in T08, outbox/inbox in T09. Part of [[src/BuildingBlocks/README|BuildingBlocks]]; references [[src/BuildingBlocks/CoffeeShop.Contracts/README|Contracts]].

| Type | Role |
|---|---|
| `MessagingExtensions.AddKafkaMessaging(config)` | Called once by the host: binds `Kafka` options (`ConnectionStrings:kafka` from Aspire wins), registers publisher, `kafka` readiness check, topic initializer |
| `MessagingExtensions.AddEventHandler<TEvent, THandler>(consumerGroup)` | Called by modules with their own name as consumer group |
| `IEventPublisher` / `KafkaEventPublisher` | `PublishAsync(key, event)`: JSON body, `event-type` header, topic from `[Topic]`. `Acks.All`; idempotence off when an Event Hubs connection string is set |
| `IEventHandler<TEvent>` | Implemented by modules; resolved in a new DI scope per message |
| `KafkaConsumerService` | One background consumer per handler; commits after success, so at-least-once: **handlers must be idempotent**. Retries forever on errors (DLQ is a TODO for T08) |
| `KafkaOptions` | `BootstrapServers`, `ConnectionString` (SASL_SSL/PLAIN for Event Hubs), `CreateTopics` |
| `TopicCatalog` | The 9 target topics (`<domain>.<entity>.v1`, partitions, compaction). Event Hubs Standard allows 10; adding one needs a decision |
| `KafkaTopicInitializer` | Creates `TopicCatalog` topics at startup when `Kafka:CreateTopics=true` (local only; Bicep owns them in Azure) |
| `KafkaHealthCheck` | Readiness: broker metadata within 5 s |

> [!warning] Topic names differ today
> The scaffold events in [[src/BuildingBlocks/CoffeeShop.Contracts/README|Contracts]] publish to old names such as `ordering.order-placed`, while `TopicCatalog` lists the target `*.v1` topics. T07/T08 align them.
