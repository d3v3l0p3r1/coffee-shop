---
tags:
  - type/project
  - layer/building-block
  - status/scaffold
aliases:
  - Messaging
---

# CoffeeShop.Messaging

Thin wrapper over `Confluent.Kafka` (decision D6). T07 added the CloudEvents envelope and one consumer per module; retry/DLQ arrive in T08, outbox/inbox in T09. Part of [[src/BuildingBlocks/README|BuildingBlocks]]; references [[src/BuildingBlocks/CoffeeShop.Messaging.Abstractions/README|Messaging.Abstractions]].

| Type | Role |
|---|---|
| `MessagingExtensions.AddKafkaMessaging(config)` | Called once by the host: binds `Kafka` options (`ConnectionStrings:kafka` from Aspire wins), registers publisher, `kafka` readiness check, topic initializer |
| `MessagingExtensions.AddEventHandler<TEvent, THandler>(consumerGroup)` | Called by modules with their own name as consumer group |
| `IEventPublisher` / `KafkaEventPublisher` | `PublishAsync(key, event)`: JSON body, CloudEvents headers (`ce_type`, `ce_id`, `traceparent`, `store-id`, ...), topic from `[EventType]`. `Acks.All`; idempotence off when an Event Hubs connection string is set |
| `IEventHandler<TEvent>` | Implemented by modules; resolved in a new DI scope per message |
| `KafkaConsumerService` | `ModuleConsumer`: one background consumer per module group, subscribed to the topics of its handlers, dispatches by `ce_type` and skips other types. Commits after success, so at-least-once: **handlers must be idempotent**. Retries forever on errors (DLQ in T08). `ConsumerTopology`: group → handled `ce_type`s |
| `KafkaOptions` | `BootstrapServers`, `ConnectionString` (SASL_SSL/PLAIN for Event Hubs), `CreateTopics` |
| `TopicCatalog` | The 9 target topics (`<domain>.<entity>.v1`, partitions, compaction). Event Hubs Standard allows 10; adding one needs a decision |
| `KafkaTopicInitializer` | Creates `TopicCatalog` topics at startup when `Kafka:CreateTopics=true` (local only; Bicep owns them in Azure) |
| `KafkaHealthCheck` | Readiness: broker metadata within 5 s |

Events publish to the `*.v1` topics of `TopicCatalog` (see each event's `[EventType]`).
