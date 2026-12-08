---
tags:
  - type/project
  - layer/hosting
aliases:
  - Host
  - CoffeeShop.Host
---

# CoffeeShop.Host

**The one deployable.** Composition root only: no business logic here. Part of [[src/README|src]].

| File | Role |
|---|---|
| `Program.cs` | `AddServiceDefaults`, OpenAPI, `AddKafkaMessaging`, Postgres readiness check, `AddCoffeeShopAuthentication` (T14), `AddModules(typeof(CatalogModule), …)` for all seven modules, then `UseCoffeeShopAuthentication` (Entra + staff token → effective user; store and actor → `ScopeContext`), `MapDefaultEndpoints` and `MapModules`. The default-deny policy, rate limits and CORS come with T15. `public partial class Program` for `WebApplicationFactory`. |
| `MigrateCommand.cs` | `CoffeeShop.Host migrate [--module <name>]`: runs module migrations through `MigrationRunner` and exits. The host never migrates on startup. |
| `BootstrapDatabaseCommand.cs` | `CoffeeShop.Host bootstrap-db --principal <identity>`: run once per environment by the `job-coffeeshop-pg-bootstrap` job as the Postgres Entra admin; creates the host identity's role and grants `CONNECT, CREATE, TEMPORARY` on `coffeeshop`. Idempotent. See [[infra/README\|infra]]. |
| `CoffeeShop.Host.csproj` | Also the container image: `dotnet publish -t:PublishContainer` builds `coffeeshop/host` on `noble-chiseled-extra` (ICU and tzdata, non-root, port 8080). No Dockerfile. Built and deployed by `.github/workflows/deploy.yml` (T12, see [[infra/README\|infra]]). |
| `appsettings*.json` | Logging, `Security` (Entra and staff token settings, see [[src/BuildingBlocks/CoffeeShop.Security/README\|Security]]), Kafka, module switches, Development connection strings. In Azure: `ConnectionStrings:coffeeshop` without a password and `Postgres:EntraAuth=true` |

Depends on [[src/ServiceDefaults/CoffeeShop.ServiceDefaults/README|ServiceDefaults]], [[src/BuildingBlocks/CoffeeShop.Modularity/README|Modularity]], [[src/BuildingBlocks/CoffeeShop.Security/README|Security]], [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]] and every module implementation project in [[src/Modules/README|Modules]]. Architecture rule 3: the host may use a module only through its `<Name>Module` class.

## Add a module to the host

1. Add a `ProjectReference` to `CoffeeShop.<Name>` in `CoffeeShop.Host.csproj`.
2. Add `typeof(<Name>Module)` to `AddModules(...)` in `Program.cs`.

## Endpoints

`/alive`, `/health`, `/openapi/v1.json` (Development), and each enabled module under `/api/<module>`, including `/api/<module>/_ping` for the deployment smoke test. Authentication arrives in T14 (`AddCoffeeShopAuthentication`, commented out in `Program.cs`).

Tests: `CoffeeShop.Host.Tests` in [[tests/Integration/README|tests/Integration]].
