# T04 · Repository baseline and conversion of the scaffold into a modular monolith

**Phase:** 1 Foundation (weeks 3–5) · **Estimate:** M

## Goal
The `coffee-shop` monorepo has the modular-monolith layout, build settings and standards from the plan, and the existing scaffold (commit `28a5df9`, five separate service projects) is converted into modules inside one host.

## Plan refs
§3 (modular monolith rules), §12 (layout, standards), §8.3 (PostgreSQL, schema per module), §14 (no Dockerfile, `PublishContainer`).

## Depends on
T01 (D8, D9 confirmed; D1 and D16 already decided).

## Context: what the scaffold has today
The bundle `coffee-shop.bundle` contains a first scaffold built as separate microservices. It differs from the plan:

| Scaffold today | Plan v0.3 | Action |
|---|---|---|
| 5 service projects `src/Services/<S>/CoffeeShop.<S>.Api`, each with its own `Program.cs`, plus `src/Gateway` (YARP) | One host `src/Host/CoffeeShop.Host`; modules `src/Modules/<S>/CoffeeShop.<S>` + `.Contracts` | Move each service's code into a module project (class library, `Microsoft.NET.Sdk` + `FrameworkReference Microsoft.AspNetCore.App`); turn its `Program.cs` into `Add<S>Module` / `Map<S>Module`; delete the per-service `Program.cs`, `launchSettings.json`, `appsettings.json` |
| YARP Gateway project | No gateway at start (clients → Container Apps ingress → host) | Remove `src/Gateway`; keep its route table in `docs/` for T44 |
| Azure SQL for Catalog/Ordering/Payments, Cosmos DB for Loyalty, Postgres for Inventory | PostgreSQL, one DB, schema per module | Switch all modules to Npgsql with a default schema; drop SQL Server and Cosmos packages, compose services and Bicep |
| `docker-compose.yml` + manual `dotnet run` per service | Aspire AppHost runs the host, Kafka, Postgres | Replace with AppHost (T05); delete compose once AppHost works |
| `Dockerfile` | `dotnet publish /t:PublishContainer` | Delete after T12 builds images |
| One shared `CoffeeShop.Contracts` with one topic per event | Per-module `.Contracts`; one topic per aggregate, event type in header | Split and rename in T07 |
| Publisher sends directly, no outbox; consumer retries forever | Outbox, inbox, retry/DLQ, consumer group per module | Replace in T08/T09 |
| Ordering calls Catalog over HTTP for prices | Ordering keeps a local menu copy from events | Replace in T18 |
| Barista queue inside Ordering | Separate Barista module | New module in T19 |
| `infra/main.bicep` with SQL admin passwords, one app per service | Bicep, one container app, managed identity, Entra auth | Rework in T11 |

Keep what fits: solution file (`CoffeeShop.slnx`), `Directory.Build.props`, central package management, the business code inside the services as a starting point.

## Scope
**In:** folder layout; host project; module projects (7, Loyalty and Notifications as empty modules switched off); `.Contracts` projects; `Directory.Build.props`, `Directory.Packages.props`, `global.json`; `.editorconfig`; analyzers; `README.md`; `docs/` skeleton; branch protection; Dependabot; removal of SQL Server/Cosmos/Gateway.
**Out:** module registration mechanics and architecture tests (T05); building blocks (T06–T09); CI workflow content (T10).

## Design

### Target layout
```
coffee-shop/
├─ README.md
├─ docs/{adr,runbooks,diagrams,ux}/
├─ src/
│  ├─ AppHost/CoffeeShop.AppHost/
│  ├─ ServiceDefaults/CoffeeShop.ServiceDefaults/
│  ├─ Host/CoffeeShop.Host/                    # the one deployable
│  ├─ BuildingBlocks/
│  │  ├─ CoffeeShop.Modularity/                # IModule, registration, enable/disable (T05)
│  │  ├─ CoffeeShop.Messaging/                 # T08, T09
│  │  ├─ CoffeeShop.Persistence/               # T06
│  │  └─ CoffeeShop.Security/                  # T14
│  ├─ Modules/<Name>/
│  │  ├─ CoffeeShop.<Name>/                    # internal implementation
│  │  ├─ CoffeeShop.<Name>.Contracts/          # events, query interfaces, DTOs
│  │  └─ CoffeeShop.<Name>.Tests/
│  │     Name ∈ Catalog, Ordering, Payments, Barista, Inventory, Loyalty, Notifications
│  └─ Web/{Pos,Customer,Admin}/
├─ tests/{Architecture,Integration,Contracts,Load}/
├─ infra/
├─ .github/{workflows,dependabot.yml,pull_request_template.md,CODEOWNERS}
├─ Directory.Build.props
├─ Directory.Packages.props
├─ global.json
└─ .editorconfig
```

### Build settings
`Directory.Build.props` adds: `AnalysisLevel` `latest-recommended`, `EnforceCodeStyleInBuild` true, `InvariantGlobalization` true for the host. Module implementation projects add `InternalsVisibleTo` only for their own `.Tests` project.
`global.json`: pin the .NET 10 SDK minimum (`10.0.100`, `rollForward: latestFeature`) so any 10.0.x SDK satisfies it.

### Repo rules
- `main` protected: PR required, 1 approval, CI green, squash merge.
- Conventional commits (`feat(ordering): …`, scope = module name), checked in CI (T10).
- Dependabot weekly for NuGet and GitHub Actions; grouped minor/patch updates.
- CODEOWNERS: BuildingBlocks, `*.Contracts` projects and infra need tech lead review (contract changes affect other modules).

## Acceptance criteria
1. `dotnet build CoffeeShop.slnx` succeeds with zero warnings on a clean clone.
2. Exactly one executable project in `src/` besides AppHost and the web apps: `CoffeeShop.Host`.
3. No project references `Microsoft.EntityFrameworkCore.SqlServer`, `Microsoft.EntityFrameworkCore.Cosmos`, `Microsoft.Azure.Cosmos` or `Yarp.ReverseProxy`.
4. All 7 modules (implementation, `.Contracts`, `.Tests`) exist; the host starts and returns 200 on `/alive`.
5. No module implementation project references another module's implementation project (checked by hand here; automated in T05).
6. `global.json` pins .NET 10; branch protection and Dependabot are active.

## Tests
`dotnet build` and `dotnet test`.
