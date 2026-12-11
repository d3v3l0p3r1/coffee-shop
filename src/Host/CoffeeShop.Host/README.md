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
| `Program.cs` | `AddServiceDefaults`, OpenAPI, `AddKafkaMessaging`, Postgres readiness check, `AddCoffeeShopAuthentication` (T14), `AddModules(typeof(CatalogModule), …)` for all seven modules, `AddApiSurface`; pipeline: `UseModuleTags`, exception handler, status code pages, `UseApiSurface`, OpenAPI (Development), `MapDevelopmentIssuer`, `MapDefaultEndpoints`, `MapModules`, `MapPosBootstrap`. `public partial class Program` for `WebApplicationFactory`. |
| `ApiSurface.cs` | T15, section `Api`: forwarded headers only from `KnownNetworks` (the Container Apps subnet in Azure); strips incoming `X-Internal-*` (the security headers and HSTS come from `UseSecurityHeaders` in [[src/ServiceDefaults/CoffeeShop.ServiceDefaults/README\|ServiceDefaults]], first in `Program.cs`, T32); CORS default policy for `AllowedOrigins` (PWA headers incl. `X-Staff-Token`, exposes `ETag`, `Location`, `Retry-After`); body limit `MaxRequestBodyBytes` (256 KB) unless the endpoint has `[RequestSizeLimit]` → 413; then `UseCoffeeShopAuthentication` (default deny) and rate limits: `RateLimits:PerUserPerMinute` 600 per account, `PinSessionsPerDevicePerMinute` 10 on `POST /api/catalog/staff/pin-sessions`, `AnonymousPerIpPerMinute` 120; 429 with `Retry-After`; `/health` and `/alive` are exempt. One OpenAPI document per enabled module (`/openapi/<module>.json`) plus `host` (`/bff`). |
| `PosBootstrap.cs` | `GET /bff/pos/bootstrap` (policy Device): `{ menu, store, roster, serverTime }` (`menu` is the `MenuDto` of `GET /api/catalog/menu`, T16) from `ICatalogQueries` (`GetMenuAsync`, `GetCurrentStoreAsync`, `GetStaffRosterAsync`); `ETag` = hash of the content, `If-None-Match` → 304. Mapped only when Catalog is enabled.  `store` is null when the store is not configured (T17). |
| `KeyVaultSecrets.cs` | T23: when `KeyVault:Uri` is set, adds Azure Key Vault as a configuration source (managed identity) that loads only `Psp--*` secrets, so `Psp--Stripe--ApiKey` becomes `Psp:Stripe:ApiKey`. Called from `Program.cs`. |
| `MigrateCommand.cs` | `CoffeeShop.Host migrate [--module <name>]`: runs module migrations through `MigrationRunner` and exits. The host never migrates on startup. |
| `RestoreModuleCommand.cs` | `CoffeeShop.Host restore-module --module <schema> --from "<connection string>" [--rewind-consumers-to <UTC time>] [--apply]` (T34): restores one module's schema from a point-in-time restored server into the live database through `ModuleRestore` ([[src/BuildingBlocks/CoffeeShop.Persistence/README\|Persistence]]); without `--apply` it only logs row counts. With the restore time it rewinds the module's consumer group (`ConsumerGroupRewinder`). Exit codes 0 / 1 / 2 (usage). Run with the host stopped, through `infra/scripts/restore-module.sh` (the migrate job with other arguments). See [[docs/runbooks/postgres-pitr-restore\|PITR runbook]]. |
| `BootstrapDatabaseCommand.cs` | `CoffeeShop.Host bootstrap-db --principal <identity>`: run once per environment by the `job-coffeeshop-pg-bootstrap` job as the Postgres Entra admin; creates the host identity's role and grants `CONNECT, CREATE, TEMPORARY` on `coffeeshop`. Idempotent. See [[infra/README\|infra]]. |
| `CoffeeShop.Host.csproj` | Also the container image: `dotnet publish -t:PublishContainer` builds `coffeeshop/host` on `noble-chiseled-extra` (ICU and tzdata, non-root, port 8080). No Dockerfile. Built and deployed by `.github/workflows/deploy.yml` (T12, see [[infra/README\|infra]]). |
| `appsettings*.json` | Logging, `Security` (Entra and staff token settings, see [[src/BuildingBlocks/CoffeeShop.Security/README\|Security]]), Kafka, module switches, Development connection strings. In Azure: `ConnectionStrings:coffeeshop` without a password and `Postgres:EntraAuth=true` |

Depends on `CoffeeShop.Catalog.Contracts` (POS bootstrap queries), [[src/ServiceDefaults/CoffeeShop.ServiceDefaults/README|ServiceDefaults]], [[src/BuildingBlocks/CoffeeShop.Modularity/README|Modularity]], [[src/BuildingBlocks/CoffeeShop.Security/README|Security]], [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]] and every module implementation project in [[src/Modules/README|Modules]]. Architecture rule 3: the host may use a module only through its `<Name>Module` class.

## Add a module to the host

1. Add a `ProjectReference` to `CoffeeShop.<Name>` in `CoffeeShop.Host.csproj`.
2. Add `typeof(<Name>Module)` to `AddModules(...)` in `Program.cs`.

## Endpoints

All paths, owners and access rules: [[docs/routes|route table]]. In short: every endpoint needs a signed-in caller unless it says `AllowAnonymous` (probes, `_ping`, staff JWKS, PSP webhooks, OpenAPI and `/dev/token` in Development); unknown paths answer 401 without a token and 404 with one.

Local runs have no Entra tenant: the AppHost sets `Security__DevelopmentIssuer__Enabled=true`, then `POST /dev/token` with `{ "roles": ["Manager"], "storeId": "<guid>" }` returns a bearer token (see [[src/BuildingBlocks/CoffeeShop.Security/README|Security]]).

Tests: `CoffeeShop.Host.Tests` in [[tests/Integration/README|tests/Integration]].
