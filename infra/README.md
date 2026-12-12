---
tags:
  - type/folder
  - type/infra
  - status/final
aliases:
  - infra
  - Bicep
---

# infra

The single Azure environment `prod` in Bicep (plan §9, decisions D9, D12, D13; task [[docs/plan/tasks/T11-azure-infrastructure-bicep|T11]]), resource group `rg-coffeeshop-prod` in **East US 2**. Everything is created from `main.bicep`; there are no passwords or keys: every service uses Entra ID through managed identities. Back to [[CLAUDE|agent guide]]. Changes here need the owner's review (CODEOWNERS).

Layout: `main.bicep` + `main.bicepparam` (entry point), [[infra/modules/README|modules/]] (one file per resource group of things below), [[infra/scripts/README|scripts/]] (SQL and one-off procedures), [[infra/entra/README|entra/]] (app registrations, roles and device accounts for staff sign-in, T14), `topics.json` (event hubs and consumer groups).

| Module | Creates |
|---|---|
| `monitoring` | Log Analytics (30 d, 0.15 GB/day cap, alert at 80%), Application Insights, action group `ag-coffeeshop-owner` (e-mail; SMS to the on-call phone and a Teams webhook when set) |
| `network` | VNet 10.10.0.0/16, subnets `aca` (/23) and `pg` (/27, delegated), private DNS zone for Postgres |
| `identity` | `id-coffeeshop-host` (the app), `id-coffeeshop-web` (the PWA hosts: pull images only) and `id-coffeeshop-pgadmin` (database bootstrap only) |
| `acr` | Registry Basic, no admin user, AcrPull for the host identity |
| `eventhubs` | Standard 1 TU, no auto-inflate, local auth off, TLS 1.2; the topics and consumer groups of `topics.json`; Data Sender + Receiver for the host |
| `postgres` | Flexible Server B1ms, PG 17, 32 GB, 35-day backups, private access only, Entra auth only, database `coffeeshop` |
| `keyvault` | Standard, RBAC, purge protection; Secrets User + Crypto User for the host. Key `staff-token-signing` comes from `scripts/create-staff-token-key.sh` (not Bicep, so re-runs add no key version) |
| `storage` | StorageV2 LRS, shared keys off; `menu-images`, `receipts` (lifecycle: Cool after 30 days, Archive after 365, deleted after 7 years), `exports`; Blob Data Contributor for the host |
| `containerapps-env` | Consumption environment in the VNet |
| `app` | `ca-coffeeshop-host`: 0.5 vCPU / 1 GiB, external ingress, probes `/alive` + `/health`, multiple revisions, 0–1 replicas with a KEDA cron rule for opening hours. T32: `ca-coffeeshop-pos` and `ca-coffeeshop-admin` (the PWA hosts): 0.25 vCPU / 0.5 GiB, single revision, 0–1 replicas on HTTP only, identity `id-coffeeshop-web` with AcrPull only; their settings (API address, Entra authority, client id, scope) come from the Bicep |
| `job` | `job-coffeeshop-migrate` (`migrate`; `scripts/restore-module.sh` starts it with `restore-module`, T34) and `job-coffeeshop-pg-bootstrap` (`bootstrap-db`), manual |
| `comms` | Communication Services + Azure-managed email domain (receipts, T26); the host has "Communication and Email Service Owner" and gets `Email__Sender` from the `senderAddress` output |
| `budget` | Subscription budget $100/month: 50/80/100% actual, 100% forecast |
| `workbook` | Azure Workbook *Coffee shop operations* (T31): orders per hour, payment success rate, order-to-ready p50/p95, consumer lag, DLQ, outbox age, errors and 5xx per module, availability, Postgres CPU/connections/storage. Layout in `modules/workbook.json` |
| `alerts` | T31: five log alerts on the workspace (payment failures, consumer lag, outbox stuck, host 5xx, PSP refund/reconciliation), metric alerts for the DLQ event hub and Postgres CPU, a standard availability test of `/health` from 2 US locations with its alert, and the processing rule that mutes the opening-hours alerts at night. Alert list and fault tests: [[docs/runbooks/README\|runbooks]] |

`topics.json` is the single list of event hubs; `TopologyTests` in [[tests/Integration/README|tests/Integration]] fails when it drifts from `TopicCatalog` in [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]] or from the modules' consumers. The host connects to Postgres with Entra tokens (`PostgresDataSources` in [[src/BuildingBlocks/CoffeeShop.Persistence/README|Persistence]]) and creates its database role with `bootstrap-db` ([[src/Host/CoffeeShop.Host/README|Host]]).

## Provision

Prerequisites: subscription (T02 B8), `az` ≥ 2.60 with Bicep, Owner on the resource group (role assignments).

```bash
az group create -n rg-coffeeshop-prod -l eastus2
export COFFEESHOP_OWNER_EMAIL=owner@yourshop.com
export COFFEESHOP_PG_ADMIN_OBJECT_ID=$(az ad signed-in-user show --query id -o tsv)
export COFFEESHOP_PG_ADMIN_NAME=$(az ad signed-in-user show --query userPrincipalName -o tsv)
az deployment group what-if -g rg-coffeeshop-prod -p infra/main.bicepparam
az deployment group create  -g rg-coffeeshop-prod -p infra/main.bicepparam
```

The first run uses a public placeholder image with probes off. After T12 pushed the host image:

```bash
export COFFEESHOP_HOST_IMAGE=<registry>/coffeeshop-host@sha256:... COFFEESHOP_ENABLE_PROBES=true
az deployment group create -g rg-coffeeshop-prod -p infra/main.bicepparam
az containerapp job start -n job-coffeeshop-pg-bootstrap -g rg-coffeeshop-prod   # once: host role + grants
az containerapp job start -n job-coffeeshop-migrate -g rg-coffeeshop-prod        # T12 does this on every deploy
```

After a point-in-time restore of Postgres (T34) set `COFFEESHOP_PG_SERVER_NAME` to the restored server before any deployment (parameter `postgresServerName`; empty means `psql-coffeeshop-<suffix>`), see [[docs/runbooks/postgres-pitr-restore|PITR runbook]].

CORS origins of the PWAs (T15): by default the two PWA apps' own origins (their custom domains when set); `COFFEESHOP_PWA_ORIGINS` overrides them. PWA images: `COFFEESHOP_POS_IMAGE`, `COFFEESHOP_ADMIN_IMAGE` (placeholder until the first Deploy run, like the host). Their Entra client ids: `COFFEESHOP_ENTRA_POS_CLIENT_ID`, `COFFEESHOP_ENTRA_ADMIN_CLIENT_ID` (printed by `setup-entra.sh`).

Loyalty and customer sign-in (T36): off until the owner decides. Set up the customer tenant ([[infra/entra/README|infra/entra]], `setup-customers.sh`), then `export COFFEESHOP_ENABLE_LOYALTY=true COFFEESHOP_CUSTOMER_AUTHORITY=https://<subdomain>.ciamlogin.com/<tenant id>/v2.0` (parameters `enableLoyalty`, `customerAuthority`, `customerApiAudience`); the app and the migration job get `Modules__Loyalty__Enabled` and `Security__Customers__*`.

Alerts (T31): `export COFFEESHOP_ONCALL_PHONE=2125550123` (US number, digits only) for SMS and `COFFEESHOP_TEAMS_WEBHOOK_URL=<url>` for Teams (in the Teams channel: *Workflows* → "Post to a channel when a webhook request is received", copy the URL; it is a secure parameter, never commit it). Without them alerts go by e-mail only. The availability test calls `https://<custom domain or app FQDN>/health` every `availabilityFrequency` seconds (600). The night mute follows `scaleDownCron` → `scaleUpCron` in `alertTimeZone` (Windows name of `timeZone`, `Eastern Standard Time`). The host trusts `X-Forwarded-*` only from the Container Apps subnet (`Api__KnownNetworks__0`, set from the network module).

Staff sign-in (T14), once: `infra/entra/setup-entra.sh <pos origin> <admin origin>` (export the two printed `COFFEESHOP_ENTRA_*` variables before the next `create`, which sets `Security__Entra__*` on the host) and `infra/scripts/create-staff-token-key.sh rg-coffeeshop-prod`. Details in [[infra/entra/README|infra/entra]].

A second `create` with the same parameters changes nothing (`what-if` shows no changes); keep `budgetStartDate` fixed.

### Custom domains (`app.`, `pos.`, `admin.<domain>`)

1. Deploy once with `COFFEESHOP_DOMAIN=app.<domain>`, `COFFEESHOP_POS_DOMAIN=pos.<domain>` and `COFFEESHOP_ADMIN_DOMAIN=admin.<domain>`: binds the host names without certificates and requests free managed certificates.
2. Create the DNS records at the registrar: for each name a `CNAME <name> → <fqdn output>` and `TXT asuid.<name> → <verification id output>` (`hostFqdn`/`customDomainVerificationId`, `posFqdn`/`posCustomDomainVerificationId`, `adminFqdn`/`adminCustomDomainVerificationId`). This is the only manual step.
3. When the certificates show *Succeeded* (`az containerapp env certificate list -g rg-coffeeshop-prod -n cae-coffeeshop`), deploy again with `COFFEESHOP_BIND_CERTIFICATE=true` (SNI binding). Then run `infra/scripts/check-edge.sh` ([[docs/go-live/README\|go-live]]).

## Monthly cost estimate (East US 2, list prices, verify in the Azure pricing calculator)

| Item | Assumption | ≈ $/month |
|---|---|---|
| Event Hubs Standard | 1 TU × 730 h; ingress events negligible | 22 |
| PostgreSQL B1ms | compute 730 h + 32 GB storage; backup up to 32 GB free | 16 |
| Container Apps | 0.5 vCPU / 1 GiB, 1 replica ~15 h/day, minus the monthly free grant | 15–20 |
| Container Registry Basic | | 5 |
| Key Vault, Storage, Communication Services | low volume | 2–3 |
| Log Analytics / App Insights | under the 5 GB free allowance (daily cap) | 0 |
| Alerts and availability test (T31) | 5 log alert rules (4 every 5 min, 1 every 15 min), 3 metric alert rules, standard test from 2 locations every 10 min (≈ 8,600 runs) | ≈ 10–15 |
| VNet, private DNS zone | DNS zone $0.50 | 1 |
| PWA hosts (T32) | 2 × 0.25 vCPU / 0.5 GiB, scale to zero, awake only while tablets load the PWA | 1–2 |
| **Total** | | **≈ 72–86** (target ≤ 80, budget alert at 100) |

Not included: Front Door (not used at launch), PgBouncer (not available on the Burstable tier; the app's Npgsql pools are enough for one replica).

## Differences from the task text

- **T32 PWAs:** the spec puts POS, KDS, back office and API on one host name. The PWAs were built as separate static hosts (T20, T22) with their own Entra SPA redirect URIs and CORS origins, so they run as two small container apps on `pos.` and `admin.<domain>`; the API stays on `app.<domain>`.
- **T31 alerts:** Postgres CPU is averaged over 15 min, not 10 (metric alert windows are 1, 5, 15, 30 min…). Opening hours for the night mute come from the scale crons, not from each store's `opening_hours` (one shop; per-store hours would need one rule per store). Consumer lag is measured by the host (`messaging.consumer.lag_seconds`), because Event Hubs has no consumer-lag metric. The availability test runs every 10 min, not 5, to keep its cost near $10; set `availabilityFrequency=300` for faster detection. The order-to-ready p50/p95 tile reads the barista's Ready log lines, because Azure Monitor keeps no histogram buckets.
- **T31 cost:** the alert and test prices above are rough estimates; check them in the pricing calculator before go-live, and lower the availability frequency (900) if the total passes $80.

- **PgBouncer:** the built-in PgBouncer is not offered on Burstable servers, so it is off. Revisit with a General Purpose SKU.
- **Database bootstrap** runs as a Container Apps job inside the VNet with a dedicated Entra admin identity, because the server has no public endpoint; `scripts/pg-bootstrap.sql` holds the same statements.
- **Consumer groups:** the Bicep creates one Event Hubs consumer group per consuming module (`topics.json`). Whether Kafka clients need them pre-created or create their own is an open point for the first Event Hubs spike (T08 criterion 1).

## Other docs

- [[infra/scripts/reset-before-go-live|reset-before-go-live]]: data reset before the first sale (T35).
- `scripts/setup-github-oidc.sh`: Entra app with federated credentials for the Deploy workflow (T12); see [[infra/scripts/README|scripts]].
- Deployment: `.github/workflows/deploy.yml` builds the image, runs the migrate job, starts a candidate revision and promotes it after the smoke test. It is skipped until `setup-github-oidc.sh` has run and the repository variables are set. Runbooks: [[docs/runbooks/rollback|rollback]], [[docs/runbooks/db-migrations|database migrations]]. Task: [[docs/plan/tasks/T12-cd-and-migrations|T12]]. Cost and sizing: [[docs/plan/README|plan]] §9 and §16.
- **Re-running the Bicep after deployments:** pass the image that is live (`az containerapp show -n ca-coffeeshop-host -g rg-coffeeshop-prod --query "properties.template.containers[0].image" -o tsv`) as `COFFEESHOP_HOST_IMAGE`, or the template goes back to the parameter's image.
