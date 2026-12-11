---
tags:
  - type/index
aliases:
  - Agent guide
  - Vault home
---

# CLAUDE.md: agent guide

Coffee shop platform: a **.NET 10 modular monolith** (one deployable, `CoffeeShop.Host`) with seven modules that talk through **Kafka** (Azure Event Hubs in Azure) and own one **PostgreSQL** schema each. Built so any module can later become a microservice (task T44). Human overview: [[README|root README]].

> [!tip] Read the folder notes first
> Every meaningful folder has a `README.md` note: purpose, key files and types, dependencies, how to build and test. Read the note of the folder you are about to change before reading its code. The repo is also an Obsidian vault: open the repo root as a vault and follow the `[[wikilinks]]`.

## Map

| Area | Note | What is there |
|---|---|---|
| Source root | [[src/README\|src]] | layout of all projects |
| Host | [[src/Host/CoffeeShop.Host/README\|CoffeeShop.Host]] | the one deployable, composition root, `migrate` command |
| AppHost | [[src/AppHost/CoffeeShop.AppHost/README\|CoffeeShop.AppHost]] | Aspire local run: Kafka, Postgres, migrate, host, POS |
| ServiceDefaults | [[src/ServiceDefaults/CoffeeShop.ServiceDefaults/README\|CoffeeShop.ServiceDefaults]] | OpenTelemetry, `/health`, `/alive`, resilience |
| Building blocks | [[src/BuildingBlocks/README\|BuildingBlocks]] | Modularity, Messaging, Messaging.Abstractions (event envelope), Persistence (incl. audit log), Security (staff sign-in, roles, policies) |
| Modules | [[src/Modules/README\|Modules]] | Catalog, Ordering, Payments, Barista, Inventory, Loyalty, Notifications |
| Web | [[src/Web/README\|Web]] | Blazor WebAssembly PWAs (MudBlazor): counter POS and barista display, back office, shared API client |
| Tests | [[tests/README\|tests]] | architecture rules, event contract tests, host and Aspire integration tests (incl. the end-to-end counter scenarios and resilience checks), PWA bUnit and Playwright tests, k6 load test |
| Module template | [[templates/README\|templates]] | `dotnet new coffeeshop-module` |
| Tools | [[tools/DlqReplay/README\|DlqReplay]], [[tools/DevSeed/README\|DevSeed]] | replay dead-lettered messages; demo menu and staff for a local POS |
| Infrastructure | [[infra/README\|infra]] | Bicep for Azure |
| Docs | [[docs/README\|docs]] | plan, 44 task specs, decisions, ADRs, runbooks, go-live hardening, security checklist, data retention and restore drills |

## Rules that CI enforces

- A module references only BuildingBlocks and other modules' `.Contracts` projects, never another module's implementation ([[tests/Architecture/README|architecture tests]]).
- State changes between modules only through integration events over Kafka. Read-only cross-module calls only through a `.Contracts` query interface (e.g. `ICatalogQueries`).
- Each module owns one Postgres schema named after it, its own Kafka consumer group (= module name) and routes under `/api/<module>`.
- The module class (`<Name>Module : IModule`) is the only public type of a module implementation project.
- Warnings are errors; `dotnet format --verify-no-changes` must pass.

## Build, test, run

```bash
dotnet build CoffeeShop.slnx                         # zero warnings
dotnet test --solution CoffeeShop.slnx               # Microsoft.Testing.Platform (global.json)
dotnet format CoffeeShop.slnx --verify-no-changes
aspire run                                           # or: dotnet run --project src/AppHost/CoffeeShop.AppHost (needs Docker)
```

CI (`.github/workflows/pr.yml`) runs on every PR: `build` (Release + format), `unit` (architecture and module tests, coverage), `integration` and `contracts` for what changed (`.github/scripts/plan-tests.sh`), `infra` (Bicep build and lint when `infra/` changed), `deps` (vulnerable packages), `commits` (conventional PR title), optional `codeql`. Details in the [[README|root README]]. Tests that need Docker carry `[Trait("Category", "Integration")]`. `nightly.yml` runs the Playwright UI suite every night; `restore-drill.yml` opens the monthly restore-drill issue. `deploy.yml` ships every merge to `main` to Azure (image, migrate job, candidate revision, smoke test, traffic switch; see [[infra/README|infra]]). `.github/` also holds the Claude Code workflows, Dependabot config, CODEOWNERS (building blocks, `.Contracts`, `infra/` and `.github/` need the owner) and the PR template. `.mcp.json` configures the SharpLens MCP server for C# navigation.

## Working on a task

1. Find the task spec in [[docs/plan/tasks/README|the task index]] and read [[docs/plan/tasks/00-conventions|00-conventions]] once.
2. Read the folder notes of the projects you touch.
3. Much of `src/` is **scaffold code** that a later task rebuilds; the module notes say which task.
4. **Keep notes current:** when you add, move or change a project, its public types, endpoints, events or config, update that folder's `README.md` in the same PR. Add a note with frontmatter `tags` for every new meaningful folder (skip `bin/`, `obj/`, `Migrations/`).

## Note conventions

- One `README.md` per folder (GitHub shows it too). Frontmatter: `tags` (`type/…`, `module/…`, `status/…`, `phase/…`), `aliases`.
- Link with path-qualified wikilinks: `[[src/Modules/Catalog/README|Catalog]]`; inside tables escape the pipe: `\|`.
- Not covered by notes: `templates/module/**` (template content, copied into every new module), `.github/` (hidden from Obsidian), `bin/`, `obj/`.
