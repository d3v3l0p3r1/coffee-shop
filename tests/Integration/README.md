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
| `CoffeeShop.Host.Tests` | nothing external | [[src/Host/CoffeeShop.Host/README\|host]] via `WebApplicationFactory`: startup with all modules and `/alive` (`HostStartupTests`), 404 for unknown or disabled routes, module switches, query validation and `_ping` routes (`ModuleSwitchTests`), `module` tag on request activities (`ModuleTelemetryTests`), `/health` 503 when Postgres is unreachable, `infra/topics.json` matches `TopicCatalog` and the module consumers (`TopologyTests`); the API surface of T15 (`ApiSurfaceTests`: route prefixes and the startup rule, 401 by default, anonymous probes/ping/JWKS/webhook, rate limits with `Retry-After`, CORS, `X-Internal-*` stripping and security headers (T32: no framing, Permissions-Policy, HSTS outside Development and on error responses), 413 body limit, per-module OpenAPI, development issuer); POS bootstrap with ETag/304 and Device-only access against Postgres (`PosBootstrapTests`, Docker). `TestHosts` starts the host with a fake Entra issuer |
| `CoffeeShop.AppHost.Tests` | Docker | [[src/AppHost/CoffeeShop.AppHost/README\|AppHost]] tests with `Aspire.Hosting.Testing`, one shared app per run (`AspireFixture`): host becomes healthy after migrations (`AppHostSmokeTests`); walking skeleton: a Catalog item reaches Ordering's menu copy over Kafka, HTTP order (priced with NY tax, seeded Manhattan store) → Ordering outbox → Kafka → Payments order snapshot → card payment on a registered reader through the fake PSP and its webhook → `PaymentSucceeded` → order Paid, and a redelivered `OrderCreated` leaves one order snapshot (`WalkingSkeletonTests`, T13). T33 end-to-end scenarios in `Scenarios/`, each in a shop of its own (`E2EShop`: a new store with a backdated NY rate, a three-item menu priced for the fake PSP's magic cents, a manager signed in by PIN on a register, a reader, an open drawer, a barista display) driven only through the HTTP APIs: card with an 18 % tip through start/ready to `OrderCompleted`; cash rounded down with a cash tip and the receipt document; a declined card then cash; cancel unpaid and cancel paid with the automatic card refund; a partial refund publishing `RefundIssued`; an item taken off ("86", Inventory is deferred) unavailable on the menu and to orders, then back (`CounterScenarioTests`); a whole day closed with the golden Z report, PSP check included (`DayCloseScenarioTests`). `ResilienceTests` (own collection, runs alone after the others): Kafka paused 45 s while orders are taken (outbox grows, everything delivered after) and the host killed mid-way through 20 cash payments; one payment, snapshot, cash movement and ticket per order, outboxes drained. `KafkaProbe` reads a topic as an outside observer. About 5 minutes; runs on every code change in `src/` |

`CoffeeShop.Messaging.Tests` (Docker) covers [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]] against Kafka via Testcontainers: dispatch, retries, retry topic, DLQ and replay, partition pause, trace propagation, lag registration (`ConsumerTests`); consumer lag in messages and seconds with a fake clock (`ConsumerLagTests`, unit); the group membership watch that recreates a consumer stuck out of its group (`GroupMembershipWatchTests`, unit); option binding (`OptionsTests`); reading a compacted topic with tombstones (`SnapshotReaderTests`, T18); outbox atomicity and crash safety, two relays without duplicates, per-key order, latency, backlog metrics and the inbox (`OutboxTests`, `OutboxFixture`).

`CoffeeShop.Persistence.Tests` (Docker) covers [[src/BuildingBlocks/CoffeeShop.Persistence/README|Persistence]] against Postgres via Testcontainers, including the audit log (`BehaviourTests`).

`CoffeeShop.Security.Tests` (no Docker) covers [[src/BuildingBlocks/CoffeeShop.Security/README|Security]]: staff token issue, validation, expiry, tampering and JWKS (`StaffTokenServiceTests`); effective roles through the real handler on a `TestServer` with a fake Entra issuer: device-only rights, staff role on its device, store-A token rejected on a store-B device, expired token falls back to device rights, manager override records both ids, Owner `X-Store-Id`, tokens from the query string on `/hubs/*` only (`EffectiveUserTests`).
