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
  Host/CoffeeShop.Host/            the one deployable: composes modules, no business logic
  BuildingBlocks/
    CoffeeShop.Modularity/         module settings (Modules:<Name>:Enabled); IModule in T05
    CoffeeShop.Messaging/          Kafka publisher and consumers (rebuilt in T08/T09)
    CoffeeShop.Contracts/          scaffold events (split into per-module .Contracts in T07)
  Modules/<Name>/
    CoffeeShop.<Name>/             implementation, internal types, one public <Name>Module class
    CoffeeShop.<Name>.Contracts/   public surface: events, query interfaces, DTOs
    CoffeeShop.<Name>.Tests/
tests/Integration/                 host-level tests
infra/                             Bicep
docs/{adr,runbooks,diagrams,ux,plan}/
```

## Modules

| Module | Schema / route / consumer group | Status | Enabled by default |
|---|---|---|---|
| Catalog | `catalog` | scaffold code, rebuilt in T16/T17 | yes |
| Ordering | `ordering` | scaffold code, rebuilt in T18 | yes |
| Payments | `payments` | scaffold code with a fake gateway, Stripe in T23 | yes |
| Barista | `barista` | empty, T19 | yes |
| Inventory | `inventory` | scaffold code, T29 (phase 2) | yes |
| Loyalty | `loyalty` | scaffold code, T36 (phase 2) | no |
| Notifications | `notifications` | empty, T38 (phase 2) | no |

Module rules (enforced by architecture tests from T05):
- A module references only BuildingBlocks and other modules' `.Contracts` projects, never another module's implementation.
- State changes between modules only through integration events over Kafka; read-only queries through a `.Contracts` query interface (e.g. `ICatalogQueries`).
- Each module owns one Postgres schema named after it, its own consumer group and (from T09) its own outbox.
- Endpoints live under `/api/<module>`. `Modules:<Name>:Enabled=false` switches a module off completely.

## Build and test

Requirements: .NET 10 SDK (pinned in `global.json`), Docker for local infrastructure.

```bash
dotnet build CoffeeShop.slnx              # zero warnings: warnings are errors
dotnet test --solution CoffeeShop.slnx    # Microsoft.Testing.Platform runner (global.json)
dotnet format CoffeeShop.slnx --verify-no-changes
```

## Run locally

Until the Aspire AppHost lands (T05):

```bash
docker compose up -d                                  # Kafka, Kafka UI (http://localhost:8080), Postgres
dotnet run --project src/Host/CoffeeShop.Host         # http://localhost:5000
curl localhost:5000/alive
```

Database schemas are created by migrations through the host's `migrate` command (T06); the host never
changes the schema on startup.

## Configuration

| Key | Default | Meaning |
|---|---|---|
| `ConnectionStrings:coffeeshop` | local Postgres in Development | the one database; each module uses its own schema |
| `Kafka:BootstrapServers` | `localhost:9092` | Kafka or the Event Hubs Kafka endpoint (`<ns>.servicebus.windows.net:9093`) |
| `Kafka:ConnectionString` | empty | Event Hubs connection string (SASL PLAIN); managed identity replaces it in T08 |
| `Modules:<Name>:Enabled` | `true` (Loyalty, Notifications `false`) | switch a module on or off |

## Deploy to Azure

`infra/main.bicep` creates Log Analytics, Container Registry, Event Hubs (Kafka endpoint), PostgreSQL
Flexible Server with the `coffeeshop` database, and one container app `host`. T11 reworks it into the final
sub-$100/month setup with managed identity; T12 adds the deployment pipeline.
