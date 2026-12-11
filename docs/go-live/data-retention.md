# Data retention and backups

How long each kind of data is kept, what removes it, and how to see that it ran (task [[docs/plan/tasks/T34-backup-restore-and-retention|T34]], plan §8.3, §8.4, §10.1). Records the law needs (sales, payments, tax) are kept 7 years; personal data no longer than it is needed. Restores: [[docs/runbooks/postgres-pitr-restore|PITR runbook]]; drills: [[docs/go-live/restore-drills|restore drills]]. Back to [[docs/go-live/README|go-live hardening]].

## Retention matrix

| Data | Where | Keep | Mechanism | Evidence |
|---|---|---|---|---|
| Orders, lines, payments, refunds, cash drawers, Z reports, tax reports, audit logs | `ordering`, `payments`, `catalog` schemas | 7 years | no purge; review once a year (January) whether anything older than 7 years can go | row counts |
| Receipt PDFs | blob container `receipts` | 7 years (2557 days); cool after 30 days, archive after 1 year | storage lifecycle rule `receipts-retention` (T26) | `az storage account management-policy show` |
| Barista tickets | `barista.tickets` | 7 days | `TicketHousekeeping` (T19), `Barista:Retention` | log `Retention: deleted {Count} barista tickets older than …` |
| `ticket_label` (customer name on the cup) | `ordering.orders` | 2 days | `PendingOrderSweeper` (T18), `Ordering:TicketLabelRetention` | log `Retention: erased {Count} ticket labels older than …` |
| Outbox rows (sent) / inbox rows | every module schema | 7 days / 30 days | `OutboxRelay` housekeeping (T09), `Kafka:OutboxRetention`, `Kafka:InboxRetention` | log `Retention: outbox relay {Schema} deleted {Count} old outbox/inbox rows` |
| Kafka / Event Hubs events | every topic | 7 days (snapshot topics: compacted) | topic retention, `infra/topics.json` | Event Hubs entity settings |
| Stock ledger | `inventory` schema | 7 years | none (module deferred, D2) | |
| Staff profiles (name, role, PIN hash) | `catalog` schema | while employed; deactivated afterwards, the name stays on 7-year sales and tips records | back office: deactivate | |
| Loyalty personal data | `loyalty` schema | until a deletion request, or 24 months without activity **(design choice, owner to confirm)** | T36 (module off until then) | |
| Logs and traces | Log Analytics | 30 days | workspace retention (`modules/monitoring.bicep`) | |
| Postgres backups (PITR) | Azure | 35 days, locally redundant | `backupRetentionDays: 35` (`modules/postgres.bicep`) | `az postgres flexible-server show --query backup` |
| Key Vault deleted secrets | Key Vault | 90 days soft delete | `modules/keyvault.bicep` | |

Card data never reaches us: Stripe Terminal keeps it; we store the PSP's ids, brand and last four digits only.

## Check the jobs run in Prod

The three jobs log at Information only when they removed something, so on a normal day each shows up. Log Analytics, last 7 days:

```kusto
AppTraces
| where TimeGenerated > ago(7d) and Message startswith "Retention:"
| extend job = case(Message has "barista tickets", "barista tickets", Message has "ticket labels", "ticket labels", "outbox/inbox")
| summarize runs = count(), last = max(TimeGenerated) by job
```

Expected once the shop has traded long enough: ticket labels every trading day from day 3, barista tickets and outbox/inbox rows every day from day 8. Paste the result into the drill log once after go-live (acceptance criterion 3).

## Backups

Automated by Azure: full snapshots plus transaction logs, 35 days, point-in-time restore to any second in that window into a new server. Geo-redundant backup is off (cost, decision D7); a region outage means waiting for East US 2. The restore is rehearsed monthly ([[docs/go-live/restore-drills|restore drills]]).
