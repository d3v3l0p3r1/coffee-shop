# T11 · Azure infrastructure (Bicep), one environment under $100/month

**Phase:** 1 · **Estimate:** M

## Goal
The single Azure environment (`prod`) exists, created only from Bicep in `infra/`, with managed identity and no passwords: Container Apps environment with **one app for `CoffeeShop.Host`** (which also serves the PWAs), registry, Event Hubs (Kafka), PostgreSQL with one database and a schema per module, Key Vault, storage and monitoring. It is used for integration testing until go-live (data reset before the first sale) and then serves the shop. Total cost stays under **$100/month** (estimate $65–$80, plan §16).

## Plan refs
§9.1 (resources), §9.2 (networking), §9.3 (Bicep), §9.4 (East US 2), §7.2 (topics), §16 (cost), D9, D12, D13, D16.

## Depends on
T01, T02 B8 (subscription), T05, T07 (topic list).

## Scope
**In:** Bicep modules and `prod.bicepparam`; resource group `rg-coffeeshop-prod`; identity and role assignments; database; Event Hubs topics and consumer groups; scale schedule; custom domain and managed certificate; budget.
**Out:** GitHub OIDC and deployment workflow (T12); go-live hardening checklist (T32). No dev or staging environment in Azure (D13).

## Design

### Approach
Generate an initial model with `azd init` / `aspire publish` from the AppHost, then **commit and own** the Bicep under `infra/`. The scaffold's `infra/main.bicep` (SQL admin passwords, per-event topics, Cosmos, one app per service) is replaced.

### Bicep modules (`infra/modules/*.bicep`)
| Bicep module | Settings | ≈ $/month |
|---|---|---|
| `monitoring` | Log Analytics (30 d retention, **daily cap 0.15 GB**, alert at 80%), workspace-based Application Insights | ~$0 |
| `network` | VNet `10.10.0.0/16`: subnet `aca` (/23, delegated to `Microsoft.App/environments`), subnet `pg` (/27, delegated to `Microsoft.DBforPostgreSQL/flexibleServers`), private DNS zone for Postgres | $0 |
| `acr` | Basic, admin user disabled | ~$5 |
| `identity` | one user-assigned managed identity `id-coffeeshop-host` (an extracted module gets its own later, T44) | $0 |
| `eventhubs` | **Standard, 1 TU, auto-inflate off**, local auth disabled, min TLS 1.2; one event hub per T07 topic with partition count and retention; **one consumer group per module**; host identity gets `Azure Event Hubs Data Sender` and `Data Receiver` | ~$22 |
| `postgres` | Flexible Server **Burstable B1ms**, PG 17, 32 GB, backup retention 35 d (backup storage free up to provisioned size), **private access (VNet)**, Entra auth only after bootstrap, built-in PgBouncer on; database `coffeeshop` | ~$16 |
| `keyvault` | Standard, RBAC mode, purge protection; `Key Vault Secrets User` + `Key Vault Crypto User` for the host identity | <$1 |
| `storage` | StorageV2, LRS, containers `menu-images`, `receipts`, `exports`; shared key access disabled; `Storage Blob Data Contributor` for the host identity; lifecycle rules from T26 | ~$1 |
| `containerapps-env` | Consumption, VNet integrated, Log Analytics linked | $0 |
| `app-host` | container app `ca-coffeeshop-host`: 0.5 vCPU / 1 GiB, external ingress, **custom domain `app.<domain>` with free managed certificate**, probes `/alive` + `/health`, host identity, `maxReplicas=1` (SignalR without backplane, T40), **KEDA cron scale rule: 1 replica from 30 min before opening to 30 min after closing, otherwise 0** (HTTP requests at night still wake it). Revision mode **multiple** (T12 deploys with 0% traffic first). Reusable by parameters for an extracted module (T44) | ~$20 |
| `jobs` | one ACA Job `job-coffeeshop-migrate` running the host image with `migrate` (T12), manual trigger | cents |
| `comms` | Azure Communication Services + Email domain for receipt emails (T26) | cents |
| `budget` | Subscription budget **$100/month**, alerts at 50/80/100% (and a forecast alert at 100%) to the owner | $0 |

### Database bootstrap (`infra/scripts/pg-bootstrap.sql`, run by the deployment identity)
Create the Entra principal role for `id-coffeeshop-host` (`pgaadauth_create_principal`); grant `CONNECT` and `CREATE` on `coffeeshop` (so `migrate` can create module schemas).

### Pre-go-live data reset
`infra/scripts/reset-before-go-live.md`: drop and recreate `coffeeshop` (or each module schema), re-run the migration job, clear test blobs; Kafka topics keep 7 days of test events, so **create fresh consumer groups or reset offsets to latest** for every module before opening. Done once in T35.

### Naming
`<type>-coffeeshop[-<part>]`, e.g. `evhns-coffeeshop`, `psql-coffeeshop`, `ca-coffeeshop-host`. Tags: `env=prod`, `app=coffeeshop`, `owner`.

## Acceptance criteria
1. `az deployment group create` (or `azd provision`) from an empty resource group creates everything with no manual portal steps (except the DNS records for the custom domain); a second run is a no-op.
2. No secrets or admin passwords in Bicep or parameter files; Event Hubs and Storage have local/shared-key auth disabled.
3. All 9 event hubs exist with T07 partition counts and retention, with the consumer groups of their consuming modules.
4. Postgres is not reachable from the internet; the host identity can connect to `coffeeshop`.
5. The host is at 0 replicas at night and 1 replica during opening hours (check in the portal metrics over one day).
6. Budget alert at $100 exists; the Azure pricing calculator estimate is recorded in `infra/README.md` and is ≤ $80.
7. `https://app.<domain>` serves the host with a valid managed certificate.

## Tests
`az bicep build` + `bicep lint` in CI (T10); `what-if` output attached to PRs touching `infra/**`.

## Open points
- Compacted topic (`catalog.menu-snapshot.v1`) settings on Standard: confirm in the spike.
- Whether idle billing applies while Kafka consumers poll (if not, the opening-hours cost is ~$20 as estimated; if yes, lower).
