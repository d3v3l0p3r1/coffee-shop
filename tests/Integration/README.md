---
tags:
  - type/tests
  - layer/integration
aliases:
  - Integration tests
---

# Integration tests

Part of [[tests/README|tests]].

| Project | Needs | Covers |
|---|---|---|
| `CoffeeShop.Host.Tests` | nothing external | [[src/Host/CoffeeShop.Host/README\|host]] via `WebApplicationFactory`: startup with all modules and `/alive` (`HostStartupTests`), 404 for unknown or disabled routes, module switches, query validation and `_ping` routes (`ModuleSwitchTests`), `module` tag on request activities (`ModuleTelemetryTests`), `/health` 503 when Postgres is unreachable, `infra/topics.json` matches `TopicCatalog` and the module consumers (`TopologyTests`) |
| `CoffeeShop.AppHost.Tests` | Docker | [[src/AppHost/CoffeeShop.AppHost/README\|AppHost]] tests with `Aspire.Hosting.Testing`, one shared app per run (`AspireFixture`): host becomes healthy after migrations (`AppHostSmokeTests`); walking skeleton HTTP order → Ordering outbox → Kafka → Payments inbox → `PaymentSucceeded` → order Paid, and a redelivered `OrderCreated` leaves one payment (`WalkingSkeletonTests`, T13) |

`CoffeeShop.Messaging.Tests` (Docker) covers [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]] against Kafka via Testcontainers: dispatch, retries, retry topic, DLQ and replay, partition pause, trace propagation (`ConsumerTests`); option binding (`OptionsTests`); outbox atomicity and crash safety, two relays without duplicates, per-key order, latency, backlog metrics and the inbox (`OutboxTests`, `OutboxFixture`).

`CoffeeShop.Persistence.Tests` (Docker) covers [[src/BuildingBlocks/CoffeeShop.Persistence/README|Persistence]] against Postgres via Testcontainers.
