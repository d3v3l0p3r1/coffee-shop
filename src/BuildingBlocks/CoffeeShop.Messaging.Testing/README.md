---
tags:
  - type/project
  - layer/building-block
  - type/tests
aliases:
  - Messaging.Testing
---

# CoffeeShop.Messaging.Testing

Test helpers for modules that publish or handle events (T09). Referenced only by test projects. Part of [[src/BuildingBlocks/README|BuildingBlocks]]; works on the outbox of [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]].

| Type | Use |
|---|---|
| `OutboxAssertions` | `db.ShouldHavePublishedAsync<TEvent>(key)`, `db.ShouldNotHavePublishedAsync<TEvent>(key)`, `db.OutboxEventsAsync<TEvent>(key)`: read the module's `outbox_messages` instead of Kafka |
| `db.SnapshotRowsAsync(topic)` | rows written for a compacted snapshot topic (`SnapshotRow`: store, key, type, payload or null for a tombstone; `row.As<TEvent>()`), to replay them as compaction would. `OutboxEventsAsync` reads only the event's own topic. |
| `HandlerHarness.DeliverTwiceAsync<TEvent, THandler>(services, module, event, snapshot)` | Delivers the same message twice through the inbox and checks the effect happens once. Every handler needs this test. |
| `MessagingAssertionException` | thrown by the assertions |
