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
| `CoffeeShop.Host.Tests` | nothing external | [[src/Host/CoffeeShop.Host/README\|host]] via `WebApplicationFactory`: startup with all modules and `/alive` (`HostStartupTests`), 404 for unknown or disabled routes, module switches and query validation (`ModuleSwitchTests`), `module` tag on request activities (`ModuleTelemetryTests`), `/health` 503 when Postgres is unreachable |
| `CoffeeShop.AppHost.Tests` | Docker | [[src/AppHost/CoffeeShop.AppHost/README\|AppHost]] smoke test with `Aspire.Hosting.Testing`: host becomes healthy after migrations (`AppHostSmokeTests`) |

T06 ([PR 11](https://github.com/d3v3l0p3r1/coffee-shop/pull/11)) adds `CoffeeShop.Persistence.Tests` here (Postgres via Testcontainers).
