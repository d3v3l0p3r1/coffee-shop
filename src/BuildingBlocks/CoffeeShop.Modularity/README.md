---
tags:
  - type/project
  - layer/building-block
aliases:
  - Modularity
---

# CoffeeShop.Modularity

The module contract and host-side registration. Part of [[src/BuildingBlocks/README|BuildingBlocks]]. Depends only on the ASP.NET Core shared framework.

| Type | Role |
|---|---|
| `IModule` | `Name` (lower-case: schema, consumer group, `/api/<name>`), `EnabledByDefault`, `ProvidedQueries`, `RequiredQueries`, `ExtraRoutePrefixes` (hub or webhook prefixes besides `/api/<name>`, e.g. `/hubs/kds`, `/webhooks/psp`), `Register(IHostApplicationBuilder)`, `Map(WebApplication)`. Implementations: public, sealed, parameterless constructor. |
| `ModuleExtensions.AddModules(params Type[])` | Creates every module, registers enabled ones. Throws on duplicate names, and when an enabled module requires a query interface that no enabled module provides (message mentions `Modules:<Owner>:BaseUrl`, HTTP clients come in T44). |
| `ModuleExtensions.MapModules()` | Maps enabled modules plus the anonymous `GET /api/<name>/_ping` (deployment smoke test, hidden from OpenAPI). Throws at startup when a module maps a route outside `/api/<name>` and its `ExtraRoutePrefixes` (T15, [[docs/routes\|route table]]). |
| `ModuleExtensions.UseModuleTags()` | Middleware, early in the pipeline: tags the request `Activity` with `module=<name>` for every path the module owns, also for requests rejected with 401 or 429. |
| `ModuleExtensions.IsOwnRoute()`, `GetModuleCatalog(IServiceCollection)` | Prefix check (used by the startup rule, OpenAPI documents and tests); the catalog before the app is built (per-module OpenAPI). |
| `ModuleExtensions.IsEnabled()` | Reads `Modules:<Name>:Enabled`, falls back to `EnabledByDefault`. |
| `ModuleCatalog` | Singleton in DI: `All` and `Enabled` modules. |

Used by [[src/Host/CoffeeShop.Host/README|CoffeeShop.Host]] and every module in [[src/Modules/README|Modules]]. Behaviour tested in `CoffeeShop.Host.Tests` (`ModuleSwitchTests`, `ModuleTelemetryTests`) in [[tests/Integration/README|tests/Integration]].
