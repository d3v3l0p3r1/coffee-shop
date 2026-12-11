---
tags:
  - type/folder
  - type/tests
aliases:
  - tests
---

# tests

Cross-cutting test projects. Module unit tests live next to each module (`src/Modules/<Name>/CoffeeShop.<Name>.Tests`, see [[src/Modules/README|Modules]]). Back to [[CLAUDE|agent guide]].

| Folder | Note | What |
|---|---|---|
| `Architecture/` | [[tests/Architecture/README\|Architecture]] | module rules, run on every PR |
| `Contracts/` | [[tests/Contracts/README\|Contracts]] | event schema snapshots and compatibility checks |
| `Integration/` | [[tests/Integration/README\|Integration]] | host tests (`WebApplicationFactory`) and Aspire smoke test (Docker) |
| `Web/` | [[tests/Web/README\|Web]] | bUnit and unit tests of the PWAs; run by the `unit` job |
| `E2E/` | [[tests/E2E/README\|E2E]] | Playwright tests of the PWAs against Aspire (Docker + Chromium); nightly in CI (`nightly.yml`) |
| `Load/` | [[tests/Load/README\|Load]] | k6 load test at 3× peak and the resilience runbook; run by hand before go-live (T33) |

All test projects: xUnit v3 on Microsoft.Testing.Platform (configured in `global.json` and `Directory.Build.props`: any project whose name ends in `Tests`). Run everything with `dotnet test --solution CoffeeShop.slnx`, one project with `dotnet test --project <path>`. Every test project writes TRX (`--report-trx`) and code coverage (`--coverage`). In CI, `tests/Integration/*` runs only when its area changed (the AppHost end-to-end scenarios on any code change in `src/`), and module tests that need Docker must carry `[Trait("Category", "Integration")]` so the `unit` job skips them.
