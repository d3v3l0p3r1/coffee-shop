# T11 · Dev infrastructure in Azure (Bicep)

**Phase:** 1 · **Estimate:** M–L

## Goal
The Dev environment exists in Azure, created only from Bicep in `infra/`, with managed identity and no passwords: Container Apps environment with **one app for `CoffeeShop.Host`** and one for the PWAs, registry, Event Hubs (Kafka), PostgreSQL with one database and a schema per module, Key Vault, storage and monitoring. The same Bicep deploys Prod later (T32) with different parameters, and can add a container app per extracted module (T44).

## Plan refs
§9.1 (resources), §9.2 (networking), §9.3 (Bicep from Aspire, then owned), §9.4 (region East US 2), §7.2 (topics), §16 (dev cost), D9, D12, D16.

## Depends on
T01 (D4, D8, D9, D12), T02 B8 (subscription), T05, T07 (topic list).

## Scope
**In:** Bicep modules and `dev.bicepparam`; resource group `rg-coffeeshop-dev`; identity and role assignments; database and schemas; Event Hubs topics and consumer groups; budgets.
**Out:** Front Door, WAF, Prod (T32); GitHub OIDC and deployment workflow (T12).

## Design

### Approach
Generate an initial model with `azd init` / `aspire publish` from the AppHost, then **commit and own** the Bicep under `infra/`; from then on edit Bicep directly. The scaffold's `infra/main.bicep` (SQL admin passwords, per-event topics, Cosmos, one app per service) is replaced.

### Bicep modules (`infra/modules/*.bicep`)
| Bicep module | Dev SKU / settings |
|---|---|
| `monitoring` | Log Analytics (30 d retention, **daily cap 1 GB**), workspace-based Application Insights |
| `network` | VNet `10.10.0.0/16`: subnet `aca` (/23, delegated to `Microsoft.App/environments`), subnet `pg` (/27, delegated to `Microsoft.DBforPostgreSQL/flexibleServers`), private DNS zone for Postgres |
| `acr` | Basic, admin user disabled (shared by Dev and Prod; lives in `rg-coffeeshop-shared`) |
| `identities` | one user-assigned managed identity for the host: `id-coffeeshop-host-dev` (an extracted module gets its own identity later, T44) |
| `eventhubs` | Standard, 1 TU (auto-inflate off in Dev), local auth **disabled**, min TLS 1.2; one event hub per topic in T07 with partition count and retention; **one consumer group per module** per T07; host identity gets `Azure Event Hubs Data Sender` and `Data Receiver` on the namespace |
| `postgres` | Flexible Server **B1ms**, PG 17, 32 GB, backup 7 d, **private access (VNet)**, Entra auth only after bootstrap, built-in PgBouncer on; database `coffeeshop`; Entra admin = deployment group |
| `keyvault` | Standard, RBAC mode, purge protection; `Key Vault Secrets User` + `Key Vault Crypto User` (staff token signing, T14) for the host identity |
| `storage` | StorageV2, LRS, HNS enabled (ADLS Gen2 for Capture later), containers `menu-images`, `receipts`, `exports`; shared key access disabled; `Storage Blob Data Contributor` for the host identity |
| `containerapps-env` | Consumption workload profile, VNet integrated, Log Analytics linked |
| `app-host` | container app `ca-coffeeshop-host-dev`: external ingress (Front Door in front only in Prod), `minReplicas=0` in Dev, `maxReplicas=1` (SignalR without backplane, T40), probes `/alive` and `/health`, env vars from T05, host identity. Reusable for an extracted module by parameters (image, enabled modules, identity, ingress internal) |
| `app-web` | container app for the PWA static host (POS/KDS, Admin) |
| `jobs` | **one** ACA Job `job-coffeeshop-migrate-dev` running the host image with `migrate` (T12), manual trigger |
| `budget` | Subscription budget for Dev at **$70/month** with alerts at 50/80/100% to owner + tech lead |

### Database bootstrap (post-deploy script `infra/scripts/pg-bootstrap.sql`, run by the deployment identity)
Create the Entra principal role for `id-coffeeshop-host-dev` (`pgaadauth_create_principal`); grant `CONNECT` on `coffeeshop` and `CREATE` on the database (so `migrate` can create module schemas). Schemas themselves are created by the migration job (T06). Later, per extracted module: a separate database and role (T44).

### Naming
`<type>-coffeeshop-<env>[-<part>]`, e.g. `evhns-coffeeshop-dev`, `psql-coffeeshop-dev`, `ca-coffeeshop-host-dev`. Tags: `env`, `app=coffeeshop`, `owner`, `costCenter`.

## Acceptance criteria
1. `az deployment group create` (or `azd provision`) from a clean resource group creates everything with no manual portal steps; a second run is a no-op.
2. No secret parameters or admin passwords in Bicep or parameter files; Event Hubs and Storage have local/shared-key auth disabled.
3. All 9 event hubs exist with the partition counts and retention from T07, and each has the consumer groups of the modules that consume it.
4. Postgres is not reachable from the public internet; the host identity can connect to `coffeeshop`.
5. Budget alert exists at $70 with 3 thresholds.
6. Monthly Dev cost estimate from the Azure pricing calculator recorded in `infra/README.md`, within $35–$70.
7. The `app-host` Bicep module can be instantiated a second time with a different name, enabled-module list and identity (validated with `what-if`, not deployed).

## Tests
`az bicep build` + `bicep lint` in CI (add to T10); `what-if` output attached to PRs touching `infra/**`.

## Open points
- Compacted topic (`catalog.menu-snapshot.v1`) settings on Standard: confirm in the spike.
- Private endpoints for Event Hubs/Key Vault are not used in MVP (cost); revisit in T32.
