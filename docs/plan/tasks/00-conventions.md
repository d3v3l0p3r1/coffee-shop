# 00 · Conventions for every task

Read this once before picking up any task. Each task spec only lists what is specific to that task; everything here applies to all of them.

Source plan: [`../README.md`](../README.md) (v0.4, 7 Dec 2026: **modular monolith first, all decisions closed**). Section numbers in specs (for example "§7.4") refer to that plan.

## How to read a spec

Every task file has the same sections:

| Section | Meaning |
|---|---|
| **Goal** | The one outcome the task delivers. |
| **Plan refs** | Plan sections this task implements. |
| **Depends on** | Tasks that must be done (or at least merged) first. |
| **Scope** | In scope / out of scope. Out-of-scope items name the task that owns them. |
| **Design** | Components, APIs, events, data model, configuration. This is the contract to implement. |
| **Acceptance criteria** | Testable statements. The task is done when every one is true and demonstrated. |
| **Tests** | Tests that must exist and pass in CI. |
| **Open points** | Items to confirm. They do not block starting the task unless marked **blocking**. |
| **Estimate** | Rough size for one developer: S ≤ 2 days, M ≤ 1 week, L ≤ 2 weeks. |

Where a spec makes a design choice that the plan left open, it is marked **(design choice)**. Change it through an ADR if the team disagrees.

## Decisions the specs build on

**All decisions were closed on 7 December 2026** ([decision log](../../decisions.md)). If one is revisited later, the affected tasks are listed in [the index](README.md#decision-impact).

| ID | Outcome |
|---|---|
| D1 | ✅ **Modular monolith first**: one deployable (`CoffeeShop.Host`), 7 modules built to become microservices later |
| D16 | ✅ Modules exchange events through **Kafka (Event Hubs) from day one** |
| D13 | ✅ **One developer (the owner) with AI coding assistants**, small-business start, **Azure under $100/month** (one environment, no Front Door). MVP leaves out inventory (T29) and the offline POS (T30); load testing is light |
| D2 | ✅ MVP is counter only (+ manual sold-out); online ordering, loyalty, notifications, inventory, offline POS in phase 2 |
| D3 | ✅ Blazor WebAssembly PWAs |
| D4 | ✅ Azure Event Hubs Standard with the Kafka endpoint |
| D5 | ✅ JSON payloads + per-module `.Contracts` projects |
| D6 | ✅ Own thin wrapper over `Confluent.Kafka` |
| D7 | ✅ No database HA at launch |
| D8 | ✅ PostgreSQL Flexible Server, one database, schema per module |
| D9 | ✅ Bicep |
| D10 | ✅ Stripe Terminal + Stripe Payments |
| D12 | ✅ East US 2 |
| D14 | ✅ Build our own tax rule table |
| D15 | ✅ No card surcharge |

## Module rules (plan §3)

These rules are what keeps a later split into microservices cheap. CI enforces them (architecture tests, T05).

- **One deployable:** `src/Host/CoffeeShop.Host`. It only composes modules: auth, rate limiting, OpenAPI, health, hub mapping, background workers. No business logic.
- **Module layout:** `src/Modules/<Name>/`
  - `CoffeeShop.<Name>`: implementation. Types are `internal` by default.
  - `CoffeeShop.<Name>.Contracts`: the module's public surface: integration events, query interfaces (e.g. `ICatalogQueries`), DTOs.
  - `CoffeeShop.<Name>.Tests`.
- A module may reference **only** BuildingBlocks and other modules' `.Contracts` projects. Never another module's implementation project.
- **State changes between modules only through integration events** (outbox → Kafka → inbox). A module never calls code in another module that writes data.
- **Read-only queries** between modules go through the other module's query interface, only where a spec says so. Today it is an in-process call. After extraction the same interface gets an HTTP client implementation.
- **Each module owns one Postgres schema** named after it (`catalog`, `ordering`, ...): its own `DbContext`, migrations history and outbox/inbox tables. No cross-schema joins, views or foreign keys.
- Each module has its **own Kafka consumer group** (= module name) and its **own outbox relay**, exactly as a separate service would.
- Entry points: `Add<Name>Module(this IHostApplicationBuilder)` and `Map<Name>Module(this WebApplication)`. Endpoints under `/api/<module>`, hubs under `/hubs/<name>`. `Modules:<Name>:Enabled=false` switches a module off completely (endpoints, consumers, relay).
- Code shared by a module and a client (for example `OrderCalculator`, used by Ordering and the offline POS) lives in that module's `.Contracts` or a small shared library, never through internals.

## Engineering rules (all code)

- `net10.0`, C# 14, nullable on, `TreatWarningsAsErrors`, .NET analyzers, `dotnet format` clean.
- Central package management (`Directory.Packages.props`). No package versions in `.csproj` files.
- ASP.NET Core **Minimal APIs**, vertical-slice folders inside each module: `Features/<FeatureName>/{Endpoint,Handler,Validator}.cs`.
- EF Core 10 + Npgsql. **Migrations never run on startup**; they run in the migration job (T12).

## Data rules (§8.4)

- IDs are **UUIDv7** (`Guid.CreateVersion7()`), generated by the caller where possible (POS generates `orderId`).
- Money is `numeric(12,2)` in Postgres and `decimal` in C#, always with an ISO currency code (`USD`). Never `double`/`float`.
- Every table has `store_id uuid not null` (multi-shop ready from day one).
- Timestamps are `timestamptz` in UTC. Each store has an IANA time zone (`America/New_York`) used only for reports and business-day boundaries.
- One database `coffeeshop`, **schema per module**. In MVP the host connects with one login (its managed identity); boundaries are enforced by architecture tests. When a module is extracted, its schema moves to its own database and gets its own login.
- Table and column names are `snake_case` (EF naming convention from T06).
- Personal customer data lives **only** in the `loyalty` schema. Events carry `customerId`, never names, emails or phone numbers.
- Retention: orders, payments, tax data **7 years**. Barista tickets purged after 7 days.

## Messaging rules (§7)

- Every producing module writes events through its **outbox** (T09). Never call the Kafka producer directly from a request handler.
- Every consumer handler runs through the module's **inbox** (T09) and must be idempotent: processing the same message twice gives the same result. Every handler has a test that proves it.
- Topic names, keys and event payloads are defined once in T07 ([event catalogue](T07-event-contracts.md#event-catalogue)). Do not invent topics in a module task; add them to T07 first.
- Only add optional fields to an event. A breaking change needs a new event type or a `.v2` topic.

## API rules

- All external traffic enters through Container Apps ingress (custom domain `app.<domain>`) to `CoffeeShop.Host` (T15) at `/api/<module>/...`. Keep these URLs stable: after an extraction a YARP gateway serves the same paths (T44).
- JSON, camelCase, `application/problem+json` (RFC 9457) for errors, with `traceId` in the body.
- Commands that create things accept a client-generated id or an `Idempotency-Key` header; repeating the call returns the original result (HTTP 200/201 with the same body), not a duplicate.
- Pagination: `?pageSize=&cursor=`, max page size 200.
- Every endpoint declares its required role(s) (T14). Default is deny.
- One OpenAPI document per module (`/openapi/<module>.json`) in Development (built-in `Microsoft.AspNetCore.OpenApi`).

## Roles (T14)

`Cashier`, `Barista`, `Manager`, `Owner`, `Admin`, plus device role `PosDevice` / `KdsDevice` and, from phase 2, `Customer`.

## Definition of done (every task)

1. Code merged to `main` through a reviewed PR with green CI (T10), **including the architecture tests**.
2. Acceptance criteria demonstrated (test, screenshot or short recording linked in the PR).
3. Unit tests for domain logic; integration tests (Testcontainers, host started with only the module under test enabled) for every endpoint and every event handler, including the idempotency test.
4. OpenTelemetry traces visible for the new endpoints and handlers, tagged with the module name.
5. Docs updated: module `README.md` (endpoints, events, query interfaces, config), ADR if a design choice changed, runbook if the task adds an operational procedure.
6. No secrets in code or config files. Configuration documented with defaults.
7. Deployed as a candidate revision and smoke-tested (once T12 exists).
