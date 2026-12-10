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
| `CoffeeShop.AppHost.Tests` | Docker | [[src/AppHost/CoffeeShop.AppHost/README\|AppHost]] tests with `Aspire.Hosting.Testing`, one shared app per run (`AspireFixture`): host becomes healthy after migrations (`AppHostSmokeTests`); walking skeleton: a Catalog item reaches Ordering's menu copy over Kafka, HTTP order (priced with NY tax, seeded Manhattan store) → Ordering outbox → Kafka → Payments order snapshot → card payment on a registered reader through the fake PSP and its webhook → `PaymentSucceeded` → order Paid, and a redelivered `OrderCreated` leaves one order snapshot (`WalkingSkeletonTests`, T13) |

`CoffeeShop.Messaging.Tests` (Docker) covers [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]] against Kafka via Testcontainers: dispatch, retries, retry topic, DLQ and replay, partition pause, trace propagation, lag registration (`ConsumerTests`); consumer lag in messages and seconds with a fake clock (`ConsumerLagTests`, unit); option binding (`OptionsTests`); reading a compacted topic with tombstones (`SnapshotReaderTests`, T18); outbox atomicity and crash safety, two relays without duplicates, per-key order, latency, backlog metrics and the inbox (`OutboxTests`, `OutboxFixture`).

`CoffeeShop.Persistence.Tests` (Docker) covers [[src/BuildingBlocks/CoffeeShop.Persistence/README|Persistence]] against Postgres via Testcontainers, including the audit log (`BehaviourTests`).

`CoffeeShop.Security.Tests` (no Docker) covers [[src/BuildingBlocks/CoffeeShop.Security/README|Security]]: staff token issue, validation, expiry, tampering and JWKS (`StaffTokenServiceTests`); effective roles through the real handler on a `TestServer` with a fake Entra issuer: device-only rights, staff role on its device, store-A token rejected on a store-B device, expired token falls back to device rights, manager override records both ids, Owner `X-Store-Id`, tokens from the query string on `/hubs/*` only (`EffectiveUserTests`).
