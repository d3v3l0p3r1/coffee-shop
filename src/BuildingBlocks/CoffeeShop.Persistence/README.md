# CoffeeShop.Persistence

Shared EF Core + Npgsql setup so every module follows the data rules (plan §8.4) without repeating code.

| Piece | What it does |
|---|---|
| `CoffeeShopDbContext` | Base of every module DbContext: `Schema` (= module name) as default schema, `decimal` → `numeric(12,2)`, `Money` → `<name>_amount numeric(12,2)` + `<name>_currency char(3)`, store query filter on `IStoreScoped`, `xmin` concurrency on `IAggregateRoot`. Override `ConfigureModel`. |
| `AddModuleDbContext<T>(schema)` | Npgsql with `Search Path=<schema>`, migrations history `<schema>.__ef_migrations_history`, migrations in the module assembly, snake_case names, data-rules interceptor. |
| `DataRulesInterceptor` | On save: throws on a non-UTC `DateTimeOffset`, fills `IAuditable` (`CreatedAt`, `UpdatedAt`, `UpdatedBy`) and an empty `StoreId` of new rows from the current store. |
| `Entity` | `Id` is a UUIDv7 (`Guid.CreateVersion7()`). |
| `Money` | Amount + ISO currency; `Money.Usd` rounds half away from zero; arithmetic throws on mixed currencies. |
| `ScopeContext` (`ICurrentStore`, `ICurrentUser`) | Scoped store and user. Set by auth middleware (T14) and the message inbox (T09; T08 passes the store in `MessageContext.StoreId`). Unset store → store-scoped queries return nothing; use `IgnoreQueryFilters()` for deliberate cross-store work. |
| `MigrationRunner` | Behind `CoffeeShop.Host migrate [--module <name>]`. |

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
PgBouncer (T11): add `No Reset On Close=true;Max Auto Prepare=0` to the connection string when using transaction pooling (port 6432).
