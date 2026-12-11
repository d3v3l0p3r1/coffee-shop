---
tags:
  - type/project
  - layer/building-block
  - status/final
aliases:
  - Messaging
---

# CoffeeShop.Messaging

Kafka building block (plan §7.1, §7.4, §11; task T08). The same code runs against local Kafka (Aspire) and Azure Event Hubs; only configuration changes. Transactional outbox and idempotent inbox since T09. Part of [[src/BuildingBlocks/README|BuildingBlocks]]; references [[src/BuildingBlocks/CoffeeShop.Messaging.Abstractions/README|Messaging.Abstractions]] (envelope, `[EventType]`).

## Use

```csharp
// Host, once
builder.AddKafkaMessaging();

// In a module's Register(builder): consumer group = module name
builder.AddModuleConsumer(OrderingModule.Name, c =>
{
    c.AddEventHandler<PaymentSucceeded, PaymentSucceededHandler>(); // topic comes from [EventType]
});

internal sealed class PaymentSucceededHandler : IEventHandler<PaymentSucceeded>
{
    public Task HandleAsync(PaymentSucceeded @event, MessageContext context, CancellationToken ct) => ...;
}
```

Business code publishes through `IEventPublisher` (scoped), then saves:

```csharp
db.Orders.Add(order);
events.Publish(order.Id.ToString(), new OrderCreated(...) { StoreId = order.StoreId });
await db.SaveChangesAsync(ct);   // the order and the event commit together
```

**Snapshots (compacted topics, T16):** `events.PublishSnapshot(topic, key, state)` writes the latest full state of an entity for a compacted topic of `TopicCatalog` (e.g. `catalog.menu-snapshot.v1`, key `menu:{id}`); `events.PublishTombstone<TEvent>(topic, key, storeId)` writes a null value, so compaction drops the key. Both go through the outbox like `Publish` (a tombstone row holds jsonb `null`; the relay sends it as a null Kafka value). Other topics are refused. Consumers skip tombstones.

**Reading a snapshot (T18):** `ISnapshotReader.ReadAsync(topic, apply, ct)` reads a compacted topic from the beginning up to the end offsets it had when the call started, with assigned partitions and no committed offsets (group id `<client>-snapshot-<machine>`, never joined). Each `SnapshotMessage(Key, Type, StoreId, Payload)` carries `ce_type` and `store-id` from the headers; `Payload` is null for a tombstone. A module uses it to build its local copy on first start (Ordering's menu replica) and applies messages with a version check, since its live consumer runs at the same time.

`IKafkaProducer` is for the outbox relay, retry/DLQ routing and the DLQ replay tool only.

## Outbox and inbox (T09)

Every module DbContext (`CoffeeShopDbContext`) has `outbox_messages` and `processed_messages` in the module schema.

- **Publish** adds an `outbox_messages` row to the owning module's DbContext in the current scope. The owner is the module in `ce_type` (`coffeeshop.<module>.<Event>.v1`), so a module publishes only its own events. Inside a handler the causation and correlation ids come from the message being handled.
- **Relay** (`OutboxRelay`, one per module DbContext in the host, `Kafka:OutboxRelay`): in one short transaction takes the module's advisory lock (one replica relays a module at a time), reads up to 100 unsent rows in publish order with `FOR UPDATE SKIP LOCKED`, produces them (keys in parallel, each key in order, a key stops at its first failure), marks them sent and commits. Woken in-process when a transaction with outbox rows commits, else polls every second. `created_at` is strictly increasing per process, so one SaveChanges' events keep their order.
- **Inbox**: the consumer runs each handler in a transaction that first inserts `(message_id, '<group>/<handler>')` into `processed_messages` (`ON CONFLICT DO NOTHING`); a duplicate is skipped. The handler's changes, the events it publishes and the inbox row commit together. This applies when the consumer group is a module with a DbContext (module name = group = schema).
- Handlers must not call external systems inside that transaction unless the call is idempotent (e.g. the payment provider with the order id as idempotency key).
- **Cleanup** (hourly, by the relay): sent outbox rows after 7 days, inbox rows after 30 days.
- **Metrics:** `outbox.pending`, `outbox.oldest_age_seconds` (tag `module`).
- **Why not LISTEN/NOTIFY:** it does not work through PgBouncer transaction pooling and needs a second connection type; the in-process signal gives the same latency for the replica that wrote the rows, and the 1 s poll covers the others.

Test helpers in `CoffeeShop.Messaging.Testing`: `db.ShouldHavePublishedAsync<TEvent>(key)`, `db.OutboxEventsAsync<TEvent>()`, and `HandlerHarness.DeliverTwiceAsync<TEvent, THandler>(services, module, event, snapshot)`, the idempotency test every handler needs.

## Configuration (`Kafka` section)

| Key | Default | Notes |
|---|---|---|
| `BootstrapServers` | `localhost:9092` | `ConnectionStrings:kafka` (set by Aspire) wins. Event Hubs: `<namespace>.servicebus.windows.net:9093`. |
| `Auth` | `None`, or `ConnectionString` when one is set | `EntraId`: SASL_SSL + OAUTHBEARER, token from `DefaultAzureCredential` (managed identity via `AZURE_CLIENT_ID`) for `https://<namespace>.servicebus.windows.net/.default`. |
| `ConnectionString` | | Fallback: SASL_SSL + PLAIN, user `$ConnectionString`. Keep it in Key Vault. |
| `EnableIdempotence` | `true` | Set `false` only if Event Hubs Standard rejects the idempotent producer. Consumers are idempotent anyway (T09). |
| `HandlerRetryDelays` | `200ms, 1s, 5s` | In-process waits, so 4 attempts. A configured list replaces the default. |
| `RetryTopicDelays` | `1m, 5m, 15m` | Retry-topic rounds before the DLQ. |
| `CreateTopics` | `false` | Development: create every `TopicCatalog` topic at startup. The AppHost sets it. |
| `OutboxRelay` | `true` | Run the outbox relays in this process. |
| `Consumers` | `true` | Run the module consumers in this process. Module tests without Kafka set `false` and drive handlers through `HandlerHarness`. |
| `ConsumerRejoinTimeout` | `1m` | A consumer out of its group this long while a broker is up is closed and created again (see below). |
| `OutboxPollInterval`, `OutboxBatchSize` | `1s`, `100` | Fallback poll and rows per relay transaction. |
| `OutboxRetention`, `InboxRetention` | `7d`, `30d` | Cleanup of sent outbox rows and inbox rows. |

## Consumer behaviour

- One `ModuleConsumer` per consumer group, on its own thread, subscribed to the module's topics plus `platform.retry.v1`. Cooperative-sticky assignment, manual commits, `earliest` reset.
- Per message: unknown `ce_type` → commit and skip. Invalid JSON or `NonRetryableException` → `platform.dlq.v1` at once. Other failures → in-process retries → `platform.retry.v1` (`x-target-group`, `x-attempt`, `x-not-before`, origin headers) → DLQ after the last round, with `x-error-type` and `x-error-message` (1 KB max).
- A retry message that is not yet due pauses its partition and is read again when due; the consumer keeps handling its other partitions.
- The offset is committed only after the handler finished or the message was handed to retry/DLQ, so a crash re-delivers.
- Group membership watch (T33): each consumer reads its own librdkafka statistics every 10 s (`GroupMembershipWatch`). If it is not a steady member (`cgrp.state` `up`, `join_state` `steady`, partitions or not) for `ConsumerRejoinTimeout` while a broker is up, the loop logs `out of the group (…) … creating the consumer again`, counts `messaging.consumer.restarts`, closes the client and subscribes with a new one from the committed offsets. Why: after a broker freeze the coordinator can reload its groups while a member is between JoinGroup and SyncGroup, and librdkafka then sometimes never finishes the join; the consumer kept polling and got nothing (the Kafka-outage test in [[tests/Integration/CoffeeShop.AppHost.Tests/Scenarios/README|Scenarios]] caught it).
- Each handler runs in its own DI scope through the inbox; `MessageContext` is also available from the scoped `MessageContextAccessor`, and the scope's current store is the event's store.

## Telemetry

ActivitySource and Meter `CoffeeShop.Messaging` (picked up by ServiceDefaults' `CoffeeShop.*`). Producer spans inject `traceparent`; consumer spans (`<topic> process`, kind Consumer) continue the trace and carry the messaging semantic-convention tags plus `module`.
Counters: `messaging.produced`, `messaging.consumed`, `messaging.failures`, `messaging.retry.count`, `messaging.dlq.count`, `messaging.consumer.restarts`; histogram `messaging.handler.duration`.
Consumer lag (T31), gauges per running group, tag `module`: `messaging.consumer.lag` (messages behind, from the high watermark Kafka reports with each fetch) and `messaging.consumer.lag_seconds` (how long the group has been behind since it was last caught up on a partition, or since its last successful poll when that is longer: a stuck handler, a dead loop or a broker/auth error all count). Paused retry partitions are not lag. The alert fires above 60 s in opening hours ([[docs/runbooks/kafka-consumer-stuck|runbook]]).

## DLQ replay

[[tools/DlqReplay/README|tools/DlqReplay]] (`DeadLetterReplayer`). See [[docs/runbooks/dlq-replay|DLQ replay runbook]].

## Rewinding a consumer group (T34)

`ConsumerGroupRewinder.RewindAsync(group, time, ct)` commits, for every partition of the group's topics and `platform.retry.v1`, the offset of the first message at or after `time`, where that is behind the committed offset. Used by `CoffeeShop.Host restore-module --rewind-consumers-to` after a module's schema was restored to that time: the module handles again what it got since, and its inbox drops what it still knows. Kafka refuses the commit while the group has members, so the host must be stopped. Retention messages of the outbox relay start with `Retention:` ([[docs/go-live/data-retention|data retention]]).

## Key files

| File | Role |
|---|---|
| `MessagingExtensions.cs` | `AddKafkaMessaging()` (host), `AddModuleConsumer(group, c => c.AddEventHandler<TEvent, THandler>())` (modules) |
| `IEventHandler.cs` | `IEventHandler<TEvent>`, `MessageContext`, `MessageContextAccessor`, `NonRetryableException` |
| `IEventPublisher.cs` / `KafkaProducer.cs` | scoped `IEventPublisher.Publish` for business code (writes the outbox); `IKafkaProducer` writes the CloudEvents envelope (relay, retry/DLQ, replay only) |
| `Outbox/OutboxEventPublisher.cs` | `IEventPublisher`: adds `outbox_messages` rows to the owning module's DbContext |
| `Outbox/OutboxRelay.cs` | `OutboxRelay` per module DbContext, `OutboxRelays` host service: send, cleanup, gauges |
| `Outbox/Inbox.cs` | runs a handler in a transaction guarded by `processed_messages` |
| `ModuleConsumer.cs` | one consumer per group: dispatch by `ce_type`, retries, retry topic, DLQ, partition pause |
| `GroupMembershipWatch.cs` | notices a consumer that stays out of its group (from the client statistics) |
| `ConsumerLag.cs` | lag of one group (messages and seconds) for the lag gauges in `MessagingTelemetry.cs` |
| `RetryHeaders.cs` | `x-target-group`, `x-attempt`, `x-not-before`, `x-error-*` |
| `KafkaOptions.cs` / `KafkaClientFactory.cs` | config and auth (None, ConnectionString, EntraId) |
| `TopicCatalog.cs` / `KafkaTopicInitializer.cs` | the 9 topics (7 domain `*.v1` plus `platform.retry.v1`, `platform.dlq.v1`; Event Hubs Standard allows 10); created at startup when `CreateTopics=true` |
| `KafkaHealthCheck.cs` | readiness: broker metadata within 5 s |
| `SnapshotReader.cs` | `ISnapshotReader`, `SnapshotMessage`: read a compacted topic to its current end (T18) |
| `MessagingTelemetry.cs` | ActivitySource and Meter |
| `DeadLetterReplayer.cs` | list and replay DLQ messages by filter |
| `ConsumerGroupRewinder.cs` | T34: moves a module's consumer group back to a time on all its topics (only back, never forward; group must be empty), after `restore-module` |

Tests: `CoffeeShop.Messaging.Tests` in [[tests/Integration/README|tests/Integration]] (Docker). Test helpers for modules: [[src/BuildingBlocks/CoffeeShop.Messaging.Testing/README|Messaging.Testing]].
