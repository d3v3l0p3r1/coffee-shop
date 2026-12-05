# Coffee Shop Platform

Back-end for the coffee shop: .NET 10 microservices that talk over Kafka, hosted on Azure Container Apps.

## Services

| Service | Port (local) | What it owns | Database | Publishes | Consumes |
|---|---|---|---|---|---|
| Gateway (YARP) | 5000 | Single entry point, routes `/api/*` | none | | |
| Catalog | 5101 | Menu items, sizes, prices | Azure SQL | `MenuItemChanged` | |
| Ordering | 5102 | Orders and the barista queue | Azure SQL | `OrderPlaced`, `OrderCompleted` | `PaymentCompleted`, `PaymentFailed` |
| Payments | 5103 | Charges and refunds | Azure SQL | `PaymentCompleted`, `PaymentFailed` | `OrderPlaced` |
| Inventory | 5104 | Stock per store, recipes | PostgreSQL | `StockLow` | `OrderCompleted` |
| Loyalty | 5105 | Customer points | Cosmos DB | | `OrderCompleted` |

Each service owns its database. Nothing reads another service's tables; data moves through events
(or, for prices, a direct call from Ordering to Catalog).

## Order flow

```
Customer ──POST /api/orders──▶ Ordering ──OrderPlaced──▶ Payments
                                  ▲                          │
                                  └──PaymentCompleted/Failed─┘
Barista  ──POST /api/orders/{id}/status (Preparing → Ready → Completed)
                                  │
                                  └──OrderCompleted──▶ Inventory (deduct stock, maybe StockLow)
                                                   └──▶ Loyalty   (award points)
```

## Why these databases

- **Azure SQL** for Catalog, Ordering and Payments: relational data that needs transactions and
  reporting. Serverless tier pauses when idle, which keeps cost low for one shop.
- **PostgreSQL** for Inventory: relational stock and recipe data, cheap Burstable tier, and it keeps
  the option of moving to any host later.
- **Cosmos DB** for Loyalty: one document per customer, read by key at the till, serverless billing.

Using one engine everywhere (for example Azure SQL for all five) is a valid simpler choice;
the code only depends on EF Core, so a service can switch provider in one line.

## Messaging

Kafka locally (Docker), **Azure Event Hubs with its Kafka endpoint** in the cloud. The services use
`Confluent.Kafka` in both places; only configuration changes (`Kafka__BootstrapServers` and
`Kafka__ConnectionString`). Topics are listed in `src/BuildingBlocks/CoffeeShop.Contracts/Events.cs`.

Delivery is at-least-once: offsets are committed after the handler succeeds, and every handler
ignores events it has already processed.

## Run locally

Requirements: .NET 10 SDK and Docker.

```bash
docker compose up -d          # Kafka, Kafka UI (http://localhost:8080), SQL Server, Postgres, Cosmos emulator
dotnet run --project src/Services/Catalog/CoffeeShop.Catalog.Api
dotnet run --project src/Services/Ordering/CoffeeShop.Ordering.Api
dotnet run --project src/Services/Payments/CoffeeShop.Payments.Api
dotnet run --project src/Services/Inventory/CoffeeShop.Inventory.Api
dotnet run --project src/Services/Loyalty/CoffeeShop.Loyalty.Api
dotnet run --project src/Gateway/CoffeeShop.Gateway
```

In Development each service creates its database on start and Catalog seeds a sample menu.
OpenAPI docs are at `http://localhost:510x/openapi/v1.json`.

Try it:

```bash
curl localhost:5000/api/menu
curl -X POST localhost:5000/api/orders -H 'Content-Type: application/json' -d '{
  "customerId": "alice", "storeId": "11111111-1111-1111-1111-111111111111",
  "lines": [{ "menuItemId": "<id from /api/menu>", "size": "Medium", "quantity": 1 }] }'
```

## Deploy to Azure

`infra/main.bicep` creates Log Analytics, Container Registry, Event Hubs (Kafka), Azure SQL,
PostgreSQL Flexible Server, Cosmos DB (serverless) and the Container Apps.

```bash
az group create -n rg-coffee-shop -l westeurope
export SQL_ADMIN_PASSWORD=... POSTGRES_ADMIN_PASSWORD=...
# 1. Infrastructure only (no images yet)
az deployment group create -g rg-coffee-shop -f infra/main.bicep -p infra/main.bicepparam -p deployApps=false
# 2. Build and push images (one per service)
az acr build -r <registry> -t coffee-shop/ordering:latest \
  --build-arg PROJECT=src/Services/Ordering/CoffeeShop.Ordering.Api/CoffeeShop.Ordering.Api.csproj .
# 3. Deploy the apps
az deployment group create -g rg-coffee-shop -f infra/main.bicep -p infra/main.bicepparam
```

## Not done yet

- EF Core migrations for the SQL and Postgres services (they use `EnsureCreated` in Development only).
- Transactional outbox, so saving an order and publishing its event can't diverge.
- A real payment provider behind `IPaymentGateway` (currently a fake that approves everything).
- Authentication (Microsoft Entra ID / Entra External ID for customers) on the gateway.
- Managed identity and Key Vault instead of passwords in connection strings.
- Tests, and a deploy workflow that builds images and runs the Bicep.
- A front end: till/POS for staff, customer ordering app, barista screen.
