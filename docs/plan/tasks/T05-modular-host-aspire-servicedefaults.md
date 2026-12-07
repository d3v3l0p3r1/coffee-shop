# T05 · Modular host, module template, architecture tests, Aspire AppHost and ServiceDefaults

**Phase:** 1 · **Estimate:** M–L

## Goal
One host process loads all modules through a common module contract, CI fails as soon as a module crosses another module's boundary, and one command (`aspire run`) starts the host, Kafka (with Kafka UI), PostgreSQL and the Aspire dashboard locally with telemetry, health checks and resilience from `ServiceDefaults`.

## Plan refs
§3.2 (module rules), §5 principles, §6 (host, inside each module), §7.1 local development, §11, §12, §13 (architecture tests).

## Depends on
T04.

## Scope
**In:** `CoffeeShop.Modularity` building block; `CoffeeShop.Host` composition root; module template (`dotnet new` template in `templates/module`); architecture tests; AppHost; ServiceDefaults; local topic creation.
**Out:** Bicep (T11); messaging code (T08); auth (T14).

## Design

### Module contract (`CoffeeShop.Modularity`)
```csharp
public interface IModule
{
    string Name { get; }                                   // "catalog", lower case = schema, consumer group, route prefix
    void Register(IHostApplicationBuilder builder);        // DbContext, handlers, query interface implementations, options
    void Map(WebApplication app);                          // app.MapGroup($"/api/{Name}") + hubs
}

// Host Program.cs
var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddCoffeeShopAuthentication();                     // T14
builder.AddModules(typeof(CatalogModule), typeof(OrderingModule), typeof(PaymentsModule),
                   typeof(BaristaModule), typeof(InventoryModule), typeof(LoyaltyModule), typeof(NotificationsModule));
var app = builder.Build();
if (args is ["migrate", ..]) return await app.MigrateModulesAsync();   // T06/T12
app.MapDefaultEndpoints();
app.MapModules();
app.Run();
```
- `AddModules` reads `Modules:<Name>:Enabled` (default true; Loyalty and Notifications default false until phase 2). A disabled module registers nothing: no endpoints, no DbContext, no consumers, no relay, no hub.
- Each module class is the only `public` type in its implementation project (plus `[assembly: InternalsVisibleTo("<Module>.Tests")]`).
- Query interfaces (e.g. `ICatalogQueries`) are declared in `.Contracts` and registered by the owning module. If the owning module is disabled, the host registers an HTTP client implementation from configuration `Modules:<Name>:BaseUrl` (prepared in T44; for now it throws a clear startup error).
- Each module tags its telemetry with `module=<name>` (ActivitySource `CoffeeShop.<Name>`, meter `CoffeeShop.<Name>`).

### Architecture tests (`tests/Architecture`, NetArchTest.Rules or ArchUnitNET)
1. A module implementation assembly depends only on: BCL/ASP.NET/EF/3rd-party packages, `CoffeeShop.Modularity|Messaging|Persistence|Security`, its own `.Contracts`, other modules' `.Contracts`.
2. `.Contracts` assemblies depend on nothing but BCL and `CoffeeShop.Messaging.Abstractions` (no EF, no ASP.NET).
3. The host depends on modules only through their public module class.
4. Every `DbContext` in module X maps all entities to schema `x` (test builds the model and checks `GetSchema()` for every entity type).
5. No public types in implementation projects except the module class.
6. No module registers a handler for an event type that it also publishes to itself through Kafka (use in-module code instead).

### AppHost (`src/AppHost/CoffeeShop.AppHost/AppHost.cs`)
```csharp
var builder = DistributedApplication.CreateBuilder(args);
var kafka = builder.AddKafka("kafka").WithKafkaUI().WithDataVolume();
var pg    = builder.AddPostgres("pg").WithDataVolume().WithPgAdmin();
var db    = pg.AddDatabase("coffeeshop");

var migrate = builder.AddProject<Projects.CoffeeShop_Host>("migrate").WithArgs("migrate")
    .WithReference(db).WaitFor(db);
var host = builder.AddProject<Projects.CoffeeShop_Host>("host")
    .WithReference(db).WithReference(kafka)
    .WaitFor(kafka).WaitForCompletion(migrate)
    .WithExternalHttpEndpoints();

builder.AddProject<Projects.CoffeeShop_Web_Pos>("pos").WithReference(host);
builder.AddProject<Projects.CoffeeShop_Web_Admin>("admin").WithReference(host);
builder.Build().Run();
```
- A dev-only init step creates all topics from the T07 catalogue with the right partition counts; broker auto-create stays **off** so local matches Event Hubs.
- Optional: Azurite for blobs (T16 images, T26 receipts); Fake PSP is built into the Payments module (T23).

### ServiceDefaults
`builder.AddServiceDefaults()` on the host: OpenTelemetry (ASP.NET Core, HttpClient, EF Core/Npgsql, runtime; `CoffeeShop.*` sources and meters; OTLP locally, Azure Monitor when `APPLICATIONINSIGHTS_CONNECTION_STRING` is set), health `/health` (readiness: DB, Kafka, each enabled module's own checks) and `/alive` (liveness), `AddStandardResilienceHandler()` on HttpClients, service discovery, problem details with `traceId`.

### Configuration keys
| Key | Local | Azure |
|---|---|---|
| `ConnectionStrings:coffeeshop` | from AppHost | Entra auth to Postgres (T11) |
| `ConnectionStrings:kafka` | from AppHost | Event Hubs FQDN `:9093` |
| `Kafka:Auth` | `None` | `EntraId` (T08) |
| `Modules:<Name>:Enabled` | `true` (Loyalty/Notifications `false`) | same |

## Acceptance criteria
1. `aspire run` starts everything; all resources healthy in the dashboard within 2 minutes; migrations finish before the host starts.
2. `/alive` and `/health` return 200; `/health` returns 503 when Postgres is stopped.
3. Setting `Modules:Barista:Enabled=false` removes Barista's endpoints, consumers and relay (test).
4. Each architecture rule fails on a deliberate violation (demonstrated in the PR) and passes on `main`.
5. `dotnet new coffeeshop-module -n Sample` creates a module that builds, passes architecture tests and appears in the host when added to `AddModules`.
6. Kafka UI shows all T07 topics with correct partition counts.
7. A trace of an HTTP call into a module shows the `module` tag.

## Tests
Architecture tests (run in CI on every PR). `tests/Integration` smoke test with `Aspire.Hosting.Testing`: start the AppHost, call `/health`.
