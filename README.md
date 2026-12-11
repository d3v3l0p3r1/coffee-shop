# Coffee Shop Platform

Software for our coffee shop in Manhattan: counter POS, barista display, payments, receipts and back office.
Built as a **.NET 10 modular monolith** on Azure Container Apps: one deployable (`CoffeeShop.Host`) with
seven modules that talk to each other through **Kafka** (Azure Event Hubs) and own one **PostgreSQL** schema each,
so any module can later move into its own microservice.

- Plan: [`docs/plan/README.md`](docs/plan/README.md) · Tasks: [`docs/plan/tasks/README.md`](docs/plan/tasks/README.md) ·
  Conventions: [`docs/plan/tasks/00-conventions.md`](docs/plan/tasks/00-conventions.md) · Decisions: [`docs/decisions.md`](docs/decisions.md)

## Layout

```
src/
  AppHost/CoffeeShop.AppHost/      Aspire: local Kafka + Kafka UI, Postgres + pgAdmin, migrate, host
  ServiceDefaults/                 OpenTelemetry, /health and /alive, resilience, problem details
  Host/CoffeeShop.Host/            the one deployable: composes modules, no business logic
  BuildingBlocks/
    CoffeeShop.Modularity/         IModule, AddModules/MapModules, Modules:<Name>:Enabled
    CoffeeShop.Messaging.Abstractions/  IntegrationEvent, [EventType], envelope headers, JSON options, EventTypeRegistry
    CoffeeShop.Messaging/          outbox publisher + relay, inbox, one Kafka consumer per module, retry/DLQ, topic catalogue
    CoffeeShop.Messaging.Testing/  outbox assertions and the handler idempotency harness
    CoffeeShop.Persistence/        EF Core base DbContext, Money, store filter, migration runner
  Web/                             Blazor WebAssembly PWAs: CoffeeShop.Pos (counter POS and /kds barista display, + .Host static host), CoffeeShop.Admin (back office, + .Host), CoffeeShop.Web.Shared
  Modules/<Name>/
    CoffeeShop.<Name>/             implementation, internal types, one public <Name>Module class
    CoffeeShop.<Name>.Contracts/   public surface: events, query interfaces, DTOs
    CoffeeShop.<Name>.Tests/
tests/Contracts/                   event schemas (schemas/*.json) + compatibility and round-trip tests
tests/Architecture/                module rules (run on every PR) + a deliberately broken fixture module
tests/Integration/                 host, persistence and Kafka messaging tests (Testcontainers) and the Aspire end-to-end scenarios
tests/Web/, tests/E2E/             PWA bUnit tests (CI) and Playwright tests against Aspire (nightly)
tests/Load/                        k6 load test and the resilience runbook (before go-live and major releases)
templates/module/                  `dotnet new coffeeshop-module` template
tools/DlqReplay/                   list / replay platform.dlq.v1 (docs/runbooks/dlq-replay.md)
tools/DevSeed/                     demo menu and staff for a local POS
infra/                             Bicep
docs/{adr,runbooks,diagrams,ux,plan,assets}/
```

## Modules

| Module | Schema / route / consumer group | Status | Enabled by default |
|---|---|---|---|
| Catalog | `catalog` | done (menu, stores, staff), T16/T17 | yes |
| Ordering | `ordering` | done (pricing, NY tax, state machine, hub), T18 | yes |
| Payments | `payments` | card payments through Stripe Terminal or a fake PSP (`Psp:Provider`, T23); cash rounded down to the nickel, cash drawers and paper-slip entry (T24) | yes |
| Barista | `barista` | done (KDS tickets, hub), T19; display `/kds`, T21 | yes |
| Inventory | `inventory` | scaffold code, T29 (phase 2) | yes |
| Loyalty | `loyalty` | scaffold code, T36 (phase 2) | no |
| Notifications | `notifications` | empty, T38 (phase 2) | no |

Module rules (enforced by `tests/Architecture`):
- A module references only BuildingBlocks and other modules' `.Contracts` projects, never another module's implementation.
- State changes between modules only through integration events over Kafka; read-only queries through a `.Contracts` query interface (e.g. `ICatalogQueries`).
- Each module owns one Postgres schema named after it, its own consumer group and (from T09) its own outbox.
- Endpoints live under `/api/<module>`. `Modules:<Name>:Enabled=false` switches a module off completely.

## Build and test

Requirements: .NET 10 SDK (pinned in `global.json`). Docker for the Aspire smoke test and local runs.

```bash
dotnet build CoffeeShop.slnx              # zero warnings: warnings are errors
dotnet test --solution CoffeeShop.slnx    # Microsoft.Testing.Platform runner (global.json)
dotnet format CoffeeShop.slnx --verify-no-changes
```

### Pull request checks (`.github/workflows/pr.yml`)

| Check | What | When |
|---|---|---|
| `build` | Release build (warnings are errors) + `dotnet format --verify-no-changes` | always |
| `unit` | architecture tests + module tests without `Category=Integration`; TRX results and a coverage summary (not blocking) | always |
| `integration` | `tests/Integration/*` and module tests with `Category=Integration` (Testcontainers); the AppHost end-to-end scenarios (T33) | only for what changed, see `.github/scripts/plan-tests.sh`; the end-to-end scenarios on any code change in `src/` |
| `contracts` | event schema compatibility (`tests/Contracts`) | a `.Contracts` project, `Messaging.Abstractions` or `tests/Contracts` changed |
| `deps` | `dotnet list package --vulnerable --include-transitive`; fails on High/Critical | always |
| `commits` | PR title is a conventional commit (squash merges use it) | always |
| `codeql` | CodeQL for C# | when the repository variable `CODE_SCANNING=true` (private repos need GitHub Code Security) |

A change to one module runs that module's tests, the tests of modules that reference its `.Contracts`, the host tests and the AppHost end-to-end scenarios; a change to `BuildingBlocks`, `Host`, `AppHost`, build files or the workflow runs everything. Mark tests that need Docker with `[Trait("Category", "Integration")]`.

`.github/workflows/nightly.yml` runs the Playwright UI suite (`tests/E2E`) every night at 07:00 UTC and on demand before a release. Load and the manual resilience checks run by hand before go-live: [tests/Load/README.md](tests/Load/README.md). `.github/workflows/restore-drill.yml` opens the monthly restore-drill issue on the first Monday of each month ([docs/go-live/restore-drills.md](docs/go-live/restore-drills.md)).

Branch protection (repo settings): require `build`, `unit`, `integration`, `contracts`, `deps`, `commits` (skipped jobs count as passed); enable secret scanning and push protection.

## Run locally

Requirements: Docker and the Aspire CLI (`dotnet tool install -g Aspire.Cli`) or just the .NET SDK.

```bash
aspire run                                            # or: dotnet run --project src/AppHost/CoffeeShop.AppHost
```

The Aspire dashboard opens with Kafka (+ Kafka UI), Postgres (+ pgAdmin), the `migrate` job and the `host`.
The host waits for `migrate` to finish; it never changes the schema on startup. All catalogue topics
(`TopicCatalog`) are created with their partition counts.

Try the flow (the same as `WalkingSkeletonTests`): `POST /api/catalog/menu`, register a reader (`POST /api/payments/terminals`), `POST /api/ordering/orders`, then `POST /api/payments/terminal-payments` once Payments has the order from Kafka; the fake PSP "taps" the card, its webhook settles the payment and the order becomes `Paid` (`GET /api/ordering/orders/{id}`).

Kafka and Postgres keep their data in Docker volumes (`coffeeshop.apphost-*-kafka-data`, `-pg-data`). If consumers log `JoinGroup failed: Inconsistent group protocol` after an upgrade of the messaging code, remove the Kafka volume (`docker volume rm <name>`) with the AppHost stopped.

## New module

```bash
dotnet new install ./templates/module
cd src/Modules && dotnet new coffeeshop-module -n Bakery
```

Then add the three projects to `CoffeeShop.slnx`, reference `CoffeeShop.Bakery` from the host and add
`typeof(BakeryModule)` to `AddModules` in `src/Host/CoffeeShop.Host/Program.cs`.

## Configuration

| Key | Default | Meaning |
|---|---|---|
| `ConnectionStrings:coffeeshop` | local Postgres in Development | the one database; each module uses its own schema |
| `Kafka:BootstrapServers` | `localhost:9092` | Kafka or the Event Hubs Kafka endpoint (`<ns>.servicebus.windows.net:9093`) |
| `Kafka:ConnectionString` | empty | Event Hubs connection string (SASL PLAIN); managed identity replaces it in T08 |
| `ConnectionStrings:kafka` | set by Aspire | overrides `Kafka:BootstrapServers` |
| `Kafka:CreateTopics` | `false` (`true` from the AppHost) | create the catalogue topics at startup (local only) |
| `Modules:<Name>:Enabled` | `true` (Loyalty, Notifications `false`) | switch a module on or off |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | set by Aspire | export traces, metrics, logs over OTLP |
| `APPLICATIONINSIGHTS_CONNECTION_STRING` | empty | export to Azure Monitor |

Endpoints: `/alive` (liveness), `/health` (readiness: Postgres, Kafka; 503 when one is down), `/openapi/v1.json` in Development.

## Deploy to Azure

One environment (`prod`, East US 2) from `infra/main.bicep`: Container Apps (one app `ca-coffeeshop-host`, scaled to zero outside opening hours), Event Hubs Standard (Kafka), PostgreSQL B1ms (private, Entra auth only), Key Vault, Storage, Communication Services, monitoring and a $100 budget. No passwords: everything uses managed identities. Estimate ≈ $61–69/month. Steps, custom domain and cost table: [infra/README.md](infra/README.md). `.github/workflows/deploy.yml` ships every merge to `main`: one image (SDK container build), the migration job, a new revision with 0% traffic, a smoke test on its own URL, then the traffic switch (owner approval once `GO_LIVE=true`). One-time setup: `infra/scripts/setup-github-oidc.sh`. Runbooks: [rollback](docs/runbooks/rollback.md), [migrations](docs/runbooks/db-migrations.md).

## Events

Every event lives in its producer's `.Contracts` project (`CoffeeShop.<Module>.Contracts/Events`) with an
`[EventType("coffeeshop.<module>.<Name>.v1", Topic = ...)]` attribute; the topic table is
`src/BuildingBlocks/CoffeeShop.Messaging/TopicCatalog.cs` (9 of the 10 event hubs of Event Hubs Standard).
Payload: JSON, camelCase, enums as strings; envelope in CloudEvents Kafka headers (`ce_id`, `ce_type`, ...).
`tests/Contracts/schemas/<ce_type>.json` is the committed contract: removing, renaming or retyping a field, or
making one required, fails the build. Only add optional fields; a breaking change needs a new type or `.v2` topic.
