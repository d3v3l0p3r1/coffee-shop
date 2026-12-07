---
tags:
  - type/folder
  - type/infra
  - status/scaffold
aliases:
  - infra
  - Bicep
---

# infra

Azure infrastructure as code in **Bicep** (decision D9), region East US 2 (D12), one environment under $100/month (D13). Back to [[CLAUDE|agent guide]].

| File | Content |
|---|---|
| `main.bicep` | Log Analytics; Container Registry (Basic) + user-assigned identity with AcrPull; Event Hubs **Standard** namespace with one event hub per topic; PostgreSQL Flexible Server 17 (B1ms) with database `coffeeshop`; Container Apps environment and one container app `host` with the Postgres and Kafka connection strings as secrets. Outputs `registryLoginServer`, `hostUrl`. |
| `main.bicepparam` | `prefix = 'cafe'`; `postgresAdminPassword` from env var `POSTGRES_ADMIN_PASSWORD`. Never put secrets in this file. |

```bash
az deployment group create -g <resource-group> -f infra/main.bicep -p infra/main.bicepparam
# first deploy, before images exist: add -p deployApps=false
```

> [!warning] Scaffold
> The event hub list still uses the scaffold topic names (`ordering.order-placed`, …), not `TopicCatalog` in [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]]. Auth uses connection strings and a Postgres admin password. [[docs/plan/tasks/T11-azure-infrastructure-bicep|T11]] reworks this into the final setup with managed identity; [[docs/plan/tasks/T12-cd-and-migrations|T12]] adds the deployment pipeline and the migrate job.

Changes here need the owner's review (CODEOWNERS). Cost and sizing: [[docs/plan/README|plan]] §9 and §16.
