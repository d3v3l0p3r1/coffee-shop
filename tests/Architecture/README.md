---
tags:
  - type/tests
  - layer/architecture
aliases:
  - Architecture tests
---

# Architecture tests

Enforce the module rules listed in [[src/Modules/README|Modules]] (plan §3.2, T05). Part of [[tests/README|tests]].

| Project | Role |
|---|---|
| `CoffeeShop.ArchitectureTests` | `ArchitectureRules.cs`: rules 1–6, each returns its violations. `ArchitectureTests.cs`: every rule has zero violations on real modules, and each rule fires on the bad fixture. `Assemblies.cs`: finds module and `.Contracts` assemblies next to the test binary. |
| `CoffeeShop.Bad` / `CoffeeShop.Bad.Contracts` | **Deliberately broken** fixture module (references another module's implementation, EF Core in contracts, second public type, wrong schema, consumes its own event). Do not "fix" it. |

When you add a module it is picked up automatically (it contains an `IModule`); `All_modules_are_found` checks the list. When you add a rule, add a matching violation to the bad fixture.
