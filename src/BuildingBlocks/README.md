---
tags:
  - type/folder
  - layer/building-block
aliases:
  - BuildingBlocks
---

# BuildingBlocks

Shared, module-agnostic infrastructure that modules and the host reference. Changes here need the owner's review (CODEOWNERS). Part of [[src/README|src]].

| Project | Note | Role | Status |
|---|---|---|---|
| `CoffeeShop.Modularity` | [[src/BuildingBlocks/CoffeeShop.Modularity/README\|Modularity]] | `IModule`, `AddModules` / `MapModules`, module switches | final shape (T05) |
| `CoffeeShop.Messaging` | [[src/BuildingBlocks/CoffeeShop.Messaging/README\|Messaging]] | Kafka publisher, consumers, topic catalogue, health check | scaffold, rebuilt in T08 / T09 |
| `CoffeeShop.Contracts` | [[src/BuildingBlocks/CoffeeShop.Contracts/README\|Contracts]] | scaffold integration events | split into per-module `.Contracts` in T07 |
| `CoffeeShop.Persistence` | `CoffeeShop.Persistence/README.md` | EF Core base `DbContext`, `Money`, migration runner | arrives with T06 ([PR 11](https://github.com/d3v3l0p3r1/coffee-shop/pull/11)) |

Rule: building blocks never reference a module.
