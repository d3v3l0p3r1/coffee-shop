# T08 · Kafka messaging building block (producer, consumer, retry, DLQ, auth)

**Phase:** 1 · **Estimate:** L (together with T09 this is the "1 to 2 weeks" in §7.4)

## Goal
A thin, well-tested wrapper over `Confluent.Kafka` 2.x in `CoffeeShop.Messaging` that every module inside the host uses to produce and consume events with the plan's reliability settings, works the same against local Kafka and Azure Event Hubs (managed identity), and routes poison messages to retry and DLQ topics.

## Plan refs
§7.1 (auth, local dev), §7.4 (producer/consumer settings, poison messages), §7.5 (KEDA), §11 (trace propagation), D6.

## Depends on
T05, T07.

## Scope
**In:** producer abstraction (used by the outbox relay only), consumer host, handler dispatch by `ce_type`, retry/DLQ, Entra OAUTHBEARER for Event Hubs, OpenTelemetry propagation and metrics, configuration, local topic bootstrap helper.
**Out:** outbox table and relay, inbox table (T09); KEDA scaler config (T11/T12).

## Design

### Public API
```csharp
// Host, once
builder.AddKafkaMessaging();                       // connection, auth, producer, shared options

// Inside OrderingModule.Register(builder): the module's own consumer group = module name
builder.AddModuleConsumer("ordering", c =>
{
    c.AddEventHandler<PaymentSucceeded, PaymentSucceededHandler>();   // topic from contract
    c.AddEventHandler<OrderReady, OrderReadyHandler>();
});

public interface IEventHandler<in TEvent> where TEvent : IntegrationEvent
{
    Task HandleAsync(TEvent @event, MessageContext context, CancellationToken ct);
}
public sealed record MessageContext(Guid MessageId, string Type, string Topic, string Key,
    Guid StoreId, string? CorrelationId, Guid? CausationId, int Attempt, DateTimeOffset OccurredAt);

// Used by the outbox relay (T09), not by business code
public interface IKafkaProducer { Task ProduceAsync(OutgoingMessage message, CancellationToken ct); }
```

### Producer settings (§7.4)
`acks=all`, `enable.idempotence=true`, `max.in.flight.requests.per.connection=5`, `linger.ms=5`, `compression.type=none` (gzip only on Premium), `message.timeout.ms=30000`, `client.id=<host>-<module>-<replica>`.
**Verify on Event Hubs Standard** in the first spike: if idempotent producer is rejected, set `enable.idempotence=false` for Event Hubs only (the scaffold already does this). Correctness does not depend on it because consumers are idempotent (T09).

### Consumer host
- **One consumer (`BackgroundService`) per enabled module**, with consumer group = module name, subscribing to all topics that module has handlers for (plus `platform.retry.v1`). Several modules in one process each get their own consumer and offsets, exactly as separate services would; moving a module out moves its consumer group with it.
- Handlers run in a DI scope that resolves only the owning module's services (its `DbContext`, inbox).
- Settings: `enable.auto.commit=false`, `auto.offset.reset=earliest`, `partition.assignment.strategy=cooperative-sticky`, `session.timeout.ms=30000`, `max.poll.interval.ms=300000`.
- Loop: consume → read `ce_type` → if no handler registered, **commit and skip** (topics carry several event types) → deserialize → open DI scope → run handler through the inbox (T09) → **commit offset after the DB transaction commits** (`StoreOffset` + periodic `Commit`, or synchronous commit per message; start with per-message commit, measure).
- Runs the blocking `Consume` on a dedicated thread (`Task.Factory.StartNew(..., LongRunning)`).
- Graceful shutdown: stop consuming, finish in-flight handler, commit, `Close()`.

### Retry and DLQ (§7.4 "poison messages")
1. **In-process retries:** 3 attempts with exponential backoff (200 ms, 1 s, 5 s) for transient exceptions (DB timeouts, `NpgsqlException` transient, `HttpRequestException`).
2. **Retry topic:** after in-process retries fail, publish the original message to `platform.retry.v1` with headers `x-origin-topic`, `x-origin-partition`, `x-origin-offset`, `x-target-group=<consumer group>`, `x-attempt=<n>`, `x-not-before=<UTC time>` (delays: 1 min, 5 min, 15 min), then commit the original offset.
3. Every consumer group also consumes `platform.retry.v1`, **skips** messages whose `x-target-group` is not its own, and waits until `x-not-before` before handling (pause partition, resume later; do not block the loop).
4. **DLQ:** after 3 retry-topic attempts, or immediately for non-retryable errors (deserialization failure, unknown version, validation exception → `NonRetryableException`), publish to `platform.dlq.v1` with headers `x-error-type`, `x-error-message` (truncated 1 KB), `x-target-group`, origin headers. Never crash-loop.
5. Metric `messaging.dlq.count` (+ log at Error) feeds the alert in T31.
6. **DLQ replay tool:** a small CLI (`tools/DlqReplay`) that reads `platform.dlq.v1` and republishes selected messages (by `ce_id` or time range) to the origin topic. Runbook in T31.

### Authentication
| Mode | When | Config |
|---|---|---|
| `None` | local Kafka | `PLAINTEXT` |
| `EntraId` | Azure Event Hubs | `SASL_SSL`, `OAUTHBEARER`; token refresh handler uses `DefaultAzureCredential` (user-assigned managed identity, `AZURE_CLIENT_ID`) for scope `https://<namespace>.servicebus.windows.net/.default` |
| `ConnectionString` | fallback | `SASL_SSL`, `PLAIN`, user `$ConnectionString`, password from Key Vault |

### Observability
- Producer injects `traceparent` from `Activity.Current`; consumer starts an `Activity` named `<topic> process` with kind `Consumer`, linked to the producer context, tags per OpenTelemetry messaging semantic conventions (`messaging.system=kafka`, `messaging.destination.name`, `messaging.kafka.consumer.group`, `messaging.message.id`).
- Metrics: messages consumed/produced, handler duration, failures, retry count, DLQ count. Consumer lag is measured by KEDA/Event Hubs metrics (T31).

## Acceptance criteria
1. A sample producer module and consumer module in the host exchange an event through local Kafka (Aspire) and through Event Hubs Standard in Dev using managed identity, without code changes (config only).
2. A handler that throws a transient exception 2 times then succeeds processes the message once, with no retry-topic message.
3. A handler that always throws: message goes to `platform.retry.v1` 3 times with growing delays, then to `platform.dlq.v1` with error headers; the consumer keeps processing other messages meanwhile.
4. A message with invalid JSON goes straight to DLQ.
5. Messages with an unregistered `ce_type` are skipped and committed.
6. Killing the consumer mid-handler and restarting re-delivers the message (offset not committed); with T09 the handler effect happens once.
7. One distributed trace shows producer span → consumer span across two modules (same process, through Kafka).
8. Two modules consuming the same topic each receive every message (separate consumer groups) and keep separate offsets.
9. The scaffold's `KafkaConsumerService`/`KafkaEventPublisher` are replaced.

## Tests
Integration tests with Testcontainers Kafka for criteria 2–7. Unit tests for header mapping and backoff schedule. One manual test against Dev Event Hubs (criterion 1), documented in the PR.

## Open points
- Event Hubs Kafka endpoint limits: check consumer groups per hub (20 on Standard) against the topic table.
- **Test transport:** an in-memory transport (`AddInMemoryMessaging()`) for fast unit/integration tests of a single module only. Dev, Azure test environments and Prod always use Kafka (D16).
