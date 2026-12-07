# T09 · Transactional outbox and idempotent inbox

**Phase:** 1 · **Estimate:** M

## Goal
Every module can (a) commit a business change and the events it causes in one Postgres transaction and have them published reliably, and (b) process each incoming message exactly once in effect, even though Kafka delivers at least once.

## Plan refs
§5 principles, §7.4 (outbox, inbox), R4, §13 (idempotency test per handler).

## Depends on
T06, T08.

## Scope
**In:** `outbox_messages` and `processed_messages` tables **in each module's schema** (EF configurations shipped in the building block, added by the module `DbContext` base), `IEventPublisher` that writes to the outbox, outbox relay background service, inbox wrapper used by the consumer host, cleanup jobs, test helpers.
**Out:** topic/handler registration (T08).

## Design

### Tables (added to every module DB via the base `DbContext`)
```sql
create table outbox_messages (
  id            uuid primary key,          -- = ce_id, UUIDv7
  store_id      uuid not null,
  topic         text not null,
  message_key   text not null,
  type          text not null,             -- ce_type
  payload       jsonb not null,
  headers       jsonb not null,            -- traceparent, correlation-id, causation-id
  created_at    timestamptz not null,
  sent_at       timestamptz null,
  attempts      int not null default 0,
  last_error    text null
);
create index ix_outbox_unsent on outbox_messages (created_at) where sent_at is null;

create table processed_messages (
  message_id    uuid not null,
  consumer      text not null,              -- consumer group + handler name
  processed_at  timestamptz not null,
  primary key (message_id, consumer)
);
```

### Publishing (business code)
```csharp
public interface IEventPublisher
{
    // Adds an outbox row to the current DbContext. Nothing is sent until SaveChanges commits.
    void Publish<TEvent>(string key, TEvent @event) where TEvent : IntegrationEvent;
}
```
- Captures `traceparent`, correlation and causation ids (causation = current `MessageContext.MessageId` when inside a handler).
- Business code calls `Publish` then `SaveChangesAsync()`. A test analyzer or code review rule: no direct `IKafkaProducer` use outside the relay.

### Outbox relay
- One relay `BackgroundService` **per enabled module**, reading only that module's `outbox_messages`. Loop: `SELECT ... WHERE sent_at IS NULL ORDER BY created_at LIMIT 100 FOR UPDATE SKIP LOCKED` in a short transaction → produce each in order → set `sent_at` → commit. Multiple replicas are safe (`SKIP LOCKED`).
- Wake-up: `LISTEN outbox` / `NOTIFY outbox` trigger after insert for low latency (< 100 ms), plus polling every 1 s as fallback. **Note:** `LISTEN/NOTIFY` does not work through PgBouncer transaction pooling; use a direct (non-pooled, port 5432) connection for the listener only.
- Per-key order: rows of the same key are sent in `created_at` order; if one fails, later rows with the same key wait.
- Failure: increment `attempts`, store `last_error`, backoff; metric `outbox.pending` and `outbox.oldest_age_seconds` (alert in T31 when > 60 s).
- Cleanup: delete sent rows older than 7 days (daily).

### Inbox (consumer side)
The consumer host (T08) wraps each handler call:
```
begin transaction
  insert into processed_messages(message_id, consumer, processed_at) values (...)
    on conflict do nothing  → if 0 rows: already processed → rollback, commit offset, return
  handler.HandleAsync(...)  (uses the same DbContext / transaction; may call IEventPublisher)
  SaveChanges
commit
commit Kafka offset
```
- Handlers must not call external systems inside the transaction unless that call is itself idempotent (e.g. PSP calls with idempotency keys).
- Cleanup: delete `processed_messages` older than 30 days (longer than topic retention 7 d + retry window).

### Test helpers (`CoffeeShop.Messaging.Testing`)
- `OutboxAssertions`: assert an event of type X with key Y was written.
- `HandlerHarness<TEvent,THandler>`: run a handler twice with the same `MessageContext` and assert state is identical (the required idempotency test).

## Acceptance criteria
1. Business change + `Publish` in one `SaveChanges`: if the transaction rolls back, no event is ever sent; if it commits, the event is sent even if the process crashes right after commit (test kills the relay and restarts it).
2. Two relay instances never send the same row twice in normal operation (test with 2 relays, 1,000 rows).
3. Events with the same key arrive in Kafka in commit order.
4. Delivering the same message twice to a handler produces one effect (harness test).
5. Median outbox-to-Kafka latency < 200 ms locally.
6. Metrics `outbox.pending` and `outbox.oldest_age_seconds` are exported.

## Tests
Integration tests (Testcontainers Postgres + Kafka) for criteria 1–5.
