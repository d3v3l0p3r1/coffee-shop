---
tags:
  - type/folder
aliases:
  - src
---

# src

All production code. One deployable ([[src/Host/CoffeeShop.Host/README|CoffeeShop.Host]]) composed from modules and building blocks. Back to [[CLAUDE|agent guide]].

| Folder | Note | Role |
|---|---|---|
| `AppHost/CoffeeShop.AppHost` | [[src/AppHost/CoffeeShop.AppHost/README\|AppHost]] | Aspire orchestration for local runs only |
| `ServiceDefaults/CoffeeShop.ServiceDefaults` | [[src/ServiceDefaults/CoffeeShop.ServiceDefaults/README\|ServiceDefaults]] | telemetry, health endpoints, resilience |
| `Host/CoffeeShop.Host` | [[src/Host/CoffeeShop.Host/README\|Host]] | composition root, no business logic |
| `BuildingBlocks/` | [[src/BuildingBlocks/README\|BuildingBlocks]] | shared infrastructure code for modules |
| `Modules/<Name>/` | [[src/Modules/README\|Modules]] | business modules, three projects each |
| `Web/` | [[src/Web/README\|Web]] | shop PWAs (Blazor WebAssembly): the counter POS (T20) and the barista display `/kds` (T21); back office (T22) follows |

## Dependency direction

```mermaid
flowchart LR
    AppHost --> Host
    Host --> ServiceDefaults
    Host --> BuildingBlocks
    Host --> Modules["Module implementations (via IModule only)"]
    Modules --> BuildingBlocks
    Modules --> Contracts["other modules' .Contracts"]
    Contracts --> Abstractions["Messaging.Abstractions (event envelope)"]
    Web["Web PWAs"] --> Contracts
    Web -. HTTP and SignalR .-> Host
```

Shared build settings live at the repo root: `Directory.Build.props` (net10.0, C# 14, nullable, warnings as errors, analyzers, `InternalsVisibleTo` the module's own `.Tests`), `Directory.Packages.props` (central package versions), `global.json` (SDK and test runner), `.editorconfig`.
