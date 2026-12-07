# T31 · Observability, alerts and runbooks

**Phase:** 4 · **Estimate:** M

## Goal
The team sees how the shop's systems are doing on one dashboard, is alerted on the problems that hurt sales, and has written runbooks for the incidents that will happen.

## Plan refs
§11 (dashboards, alerts, health, runbooks, backups, cost control), §10 (NY SHIELD breach notification), R3, R4, R6.

## Depends on
T05, T08, T09, T11, modules from phases 2–3.

## Scope
**In:** Azure Monitor workbook / dashboard, alert rules (Bicep), action groups, availability tests, cost controls, runbooks.
**Out:** backup restore test execution (T34).

## Design

### Dashboard (Azure Workbook in Bicep, `infra/modules/workbook.bicep`)
| Tile | Source |
|---|---|
| Orders per hour | custom metric `ordering.orders_created` |
| Payment success rate | `payments.succeeded / (succeeded + failed)` |
| Order-to-ready time p50/p95 | `barista.order_to_ready_seconds` |
| Consumer lag per group | Event Hubs metrics / KEDA scaler metrics (or a lag exporter job) |
| DLQ count | `messaging.dlq.count` + event hub `platform.dlq.v1` incoming messages |
| Outbox oldest age | `outbox.oldest_age_seconds` |
| Error rate per module | App Insights requests/exceptions (by `module` tag) |
| Postgres CPU, connections, storage | Postgres metrics |
| Host 5xx by module | App Insights |

### Alerts (action group: email + Teams + SMS to on-call phone)
| Alert | Condition | Severity |
|---|---|---|
| Payment failures | failure rate > 5% over 10 min (min 5 attempts) | 1 |
| DLQ message | any message in `platform.dlq.v1` | 2 |
| Consumer lag | lag > 1 min equivalent during opening hours (from store `opening_hours`) | 2 |
| Outbox stuck | oldest unsent > 60 s | 2 |
| Postgres CPU | > 80% for 10 min | 3 |
| Host 5xx | > 2% over 5 min | 2 |
| Availability | host `/health` standard availability test from 2 locations fails 2 times | 1 |
| PSP refund failed / reconciliation mismatch | from T25/T27 | 3 |
| Budget | 50/80/100% of $100 (T11) | 3 |

Opening-hours suppression via alert processing rules.

### Runbooks (`docs/runbooks/*.md`, each: symptoms, checks, steps, rollback, who to call)
`psp-down.md`, `internet-down-at-shop.md` (check 4G failover; if the POS still cannot connect: **cash only on paper** with numbered slips and the printed price list/tax table, card reader off or PSP offline mode if supported, orders called out to the barista; afterwards enter slips with T24 "Enter paper sales"; keep the slips for 3 years), `dlq-replay.md` (tool from T08), `postgres-pitr-restore.md`, `rotate-psp-key.md`, `rollback.md` (T12), `db-migrations.md` (T12), `kafka-consumer-stuck.md`, `security-incident-and-breach-notification.md` (NY SHIELD Act: assess, contain, notify affected NY residents and the NY AG when required; contacts from T02 B10).

### Cost control
Log Analytics daily cap 0.15 GB (inside the free 5 GB/month) with alert at 80%; sampling 100% for requests while volume is low, lower it if the cap is hit; host scaled to zero at night (T11); $100 budget with alerts.

## Acceptance criteria
1. Dashboard shows all tiles with live data from the Azure environment.
2. Each alert fires (before go-live) by a deliberate fault (fake PSP failure rate, poison message, stopped consumer, stuck relay) and reaches email/Teams; evidence linked.
3. All runbooks exist, are reviewed by a second developer, and two are rehearsed (internet down, DLQ replay).
4. Alerts and workbook are in Bicep (no portal-only config).
