---
tags:
  - type/project
  - layer/building-block
  - status/final
aliases:
  - Persistence
---

# CoffeeShop.Persistence

Shared EF Core + Npgsql setup so every module follows the data rules (plan §8.4) without repeating code. Part of [[src/BuildingBlocks/README|BuildingBlocks]]; the outbox and inbox logic lives in [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]]. Tests: `CoffeeShop.Persistence.Tests` in [[tests/Integration/README|tests/Integration]].

| Piece | What it does |
|---|---|
| `CoffeeShopDbContext` | Base of every module DbContext: `Schema` (= module name) as default schema, `decimal` → `numeric(12,2)`, `Money` → `<name>_amount numeric(12,2)` + `<name>_currency char(3)`, store query filter on `IStoreScoped`, `xmin` concurrency on `IAggregateRoot`. Override `ConfigureModel`. |
| `AddModuleDbContext<T>(schema)` | Npgsql with `Search Path=<schema>`, migrations history `<schema>.__ef_migrations_history`, migrations in the module assembly, snake_case names, data-rules and audit interceptors. |
| `DataRulesInterceptor` | On save: throws on a non-UTC `DateTimeOffset`, fills `IAuditable` (`CreatedAt`, `UpdatedAt`, `UpdatedBy`) and an empty `StoreId` of new rows from the current store. |
| `[Audited]`, `[AuditIgnore]`, `AuditLogEntry` (T14) | A context with `HasAuditLog => true` gets `<schema>.audit_log` (`id, store_id, actor_id, actor_role, approved_by, action, entity, entity_id, before jsonb, after jsonb, at`). `AuditInterceptor` adds one row per created, changed or deleted `[Audited]` entity in the same `SaveChanges`, with only the changed properties (all on create/delete; `Money` as `price.amount`/`price.currency`). `[AuditIgnore]` properties (PIN hashes, counters) and the `IAuditable` columns are never recorded; an update that touches only those writes no row. Modules with admin endpoints turn it on: Catalog (T14), Payments, Inventory. |
| `Entity` | `Id` is a UUIDv7 (`Guid.CreateVersion7()`). |
| `Money` | Amount + ISO currency; `Money.Usd` rounds half away from zero; arithmetic throws on mixed currencies. |
| `ScopeContext` (`ICurrentStore`, `ICurrentActor`) | Scoped store and actor (`UserId`, `Role`, `ApprovedBy`). Set by `UseCoffeeShopAuthentication` ([[src/BuildingBlocks/CoffeeShop.Security/README\|Security]], T14) and the message inbox (from the event's store, T09). The rich request identity is `CoffeeShop.Security.ICurrentUser`. Unset store → store-scoped queries return nothing; use `IgnoreQueryFilters()` for deliberate cross-store work. |
| `OutboxMessage`, `ProcessedMessage` | `outbox_messages` and `processed_messages` in every module schema (T09). Written by `IEventPublisher` and the inbox in `CoffeeShop.Messaging`, not by hand. |
| `OutboxSignal` | Wakes the module's outbox relay when a transaction that wrote outbox rows commits. |
| `MigrationRunner` | Behind `CoffeeShop.Host migrate [--module <name>]`. After a module's migrations it runs the module's `IModuleDataSeed`s. |
| `ModuleRestore` (T34) | `RestoreAsync(source, target, schema, apply, …)`: replaces one module schema's rows in the target with the source's (a PITR-restored server), in one transaction: the target rows are first copied to `<schema>_pre_restore_<yyyyMMddHHmm>`, the tables truncated and filled with binary `COPY` in foreign-key order, sequences set; row counts checked after. Refuses different migration histories and self-referencing tables. Returns a `RestoreReport` (row counts per table). Behind `CoffeeShop.Host restore-module`. |
| `IModuleDataSeed` | Idempotent reference data written by `migrate` through module code (audited, events via the outbox), e.g. Catalog's first store (T17). Register as a singleton. |
| `PostgresDataSources` | Builds every Npgsql data source. With `Postgres:EntraAuth=true` (Azure) the password is an Entra ID token of the managed identity (`AZURE_CLIENT_ID`), refreshed before it expires; the connection string carries no password (T11). |

## Migrations

The host is the startup project. Enable the module first if it is off by default.

```bash
dotnet tool install -g dotnet-ef
dotnet ef migrations add <Name> \
  --project src/Modules/Ordering/CoffeeShop.Ordering \
  --startup-project src/Host/CoffeeShop.Host \
  --context OrderingDbContext --output-dir Persistence/Migrations
# Loyalty / Notifications: prefix with Modules__Loyalty__Enabled=true

dotnet run --project src/Host/CoffeeShop.Host -- migrate                    # all enabled modules
dotnet run --project src/Host/CoffeeShop.Host -- migrate --module ordering  # one module
```

The host never migrates on startup. A module migration must not reference another schema.
PgBouncer is off in Azure (not offered on the Burstable tier, see [[infra/README|infra]]). If it is turned on later, add `No Reset On Close=true;Max Auto Prepare=0` to the connection string for transaction pooling (port 6432).
