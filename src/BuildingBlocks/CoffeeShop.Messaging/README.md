---
tags:
  - type/project
  - layer/building-block
  - status/final
aliases:
  - Messaging
---

# CoffeeShop.Messaging

Kafka building block (plan §7.1, §7.4, §11; task T08). The same code runs against local Kafka (Aspire) and Azure Event Hubs; only configuration changes. Outbox/inbox arrive in T09. Part of [[src/BuildingBlocks/README|BuildingBlocks]]; references [[src/BuildingBlocks/CoffeeShop.Messaging.Abstractions/README|Messaging.Abstractions]] (envelope, `[EventType]`).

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

Business code publishes through `IEventPublisher` (scoped). Until the outbox lands (T09) it produces directly; `IKafkaProducer` is meant for the outbox relay only.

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

## Consumer behaviour

- One `ModuleConsumer` per consumer group, on its own thread, subscribed to the module's topics plus `platform.retry.v1`. Cooperative-sticky assignment, manual commits, `earliest` reset.
- Per message: unknown `ce_type` → commit and skip. Invalid JSON or `NonRetryableException` → `platform.dlq.v1` at once. Other failures → in-process retries → `platform.retry.v1` (`x-target-group`, `x-attempt`, `x-not-before`, origin headers) → DLQ after the last round, with `x-error-type` and `x-error-message` (1 KB max).
- A retry message that is not yet due pauses its partition and is read again when due; the consumer keeps handling its other partitions.
- The offset is committed only after the handler finished or the message was handed to retry/DLQ, so a crash re-delivers.
- Each handler runs in its own DI scope; `MessageContext` is also available from the scoped `MessageContextAccessor`.

## Telemetry

ActivitySource and Meter `CoffeeShop.Messaging` (picked up by ServiceDefaults' `CoffeeShop.*`). Producer spans inject `traceparent`; consumer spans (`<topic> process`, kind Consumer) continue the trace and carry the messaging semantic-convention tags plus `module`.
Counters: `messaging.produced`, `messaging.consumed`, `messaging.failures`, `messaging.retry.count`, `messaging.dlq.count`; histogram `messaging.handler.duration`.

## DLQ replay

[[tools/DlqReplay/README|tools/DlqReplay]] (`DeadLetterReplayer`). See [[docs/runbooks/dlq-replay|DLQ replay runbook]].

## Key files

| File | Role |
|---|---|
| `MessagingExtensions.cs` | `AddKafkaMessaging()` (host), `AddModuleConsumer(group, c => c.AddEventHandler<TEvent, THandler>())` (modules) |
| `IEventHandler.cs` | `IEventHandler<TEvent>`, `MessageContext`, `MessageContextAccessor`, `NonRetryableException` |
| `IEventPublisher.cs` / `KafkaProducer.cs` | scoped `IEventPublisher` for business code; `IKafkaProducer` writes the CloudEvents envelope (outbox relay only) |
| `ModuleConsumer.cs` | one consumer per group: dispatch by `ce_type`, retries, retry topic, DLQ, partition pause |
| `RetryHeaders.cs` | `x-target-group`, `x-attempt`, `x-not-before`, `x-error-*` |
| `KafkaOptions.cs` / `KafkaClientFactory.cs` | config and auth (None, ConnectionString, EntraId) |
| `TopicCatalog.cs` / `KafkaTopicInitializer.cs` | the 9 topics (7 domain `*.v1` plus `platform.retry.v1`, `platform.dlq.v1`; Event Hubs Standard allows 10); created at startup when `CreateTopics=true` |
| `KafkaHealthCheck.cs` | readiness: broker metadata within 5 s |
| `MessagingTelemetry.cs` | ActivitySource and Meter |
| `DeadLetterReplayer.cs` | list and replay DLQ messages by filter |

Tests: `CoffeeShop.Messaging.Tests` in [[tests/Integration/README|tests/Integration]] (Docker).
