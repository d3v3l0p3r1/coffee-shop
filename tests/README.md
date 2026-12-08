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

All test projects: xUnit v3 on Microsoft.Testing.Platform (configured in `global.json` and `Directory.Build.props`: any project whose name ends in `Tests`). Run everything with `dotnet test --solution CoffeeShop.slnx`, one project with `dotnet test --project <path>`.
