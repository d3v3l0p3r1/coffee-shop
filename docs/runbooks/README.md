---
tags:
  - type/docs
  - docs/runbooks
  - phase/4
aliases:
  - Runbooks
---

# Runbooks

What to do when something breaks (task [[docs/plan/tasks/T31-observability-alerts-runbooks|T31]], plan §11). Each runbook has the same parts: when, symptoms, checks, steps, rollback, who to call. Start from the alert's description (it names the runbook) or from the symptom below. Back to [[docs/README|docs]].

| Runbook | When |
|---|---|
| [[docs/runbooks/psp-down\|PSP down]] | card payments fail (alert, severity 1), a refund failed or a day closed with PSP differences (severity 3) |
| [[docs/runbooks/internet-down-at-shop\|Internet down at the shop]] | the POS cannot reach the server: 4G failover, then cash on numbered paper slips, entered later |
| [[docs/runbooks/dlq-replay\|DLQ replay]] | a message reached `platform.dlq.v1` (alert, severity 2) |
| [[docs/runbooks/kafka-consumer-stuck\|Kafka consumer or outbox stuck]] | a module is behind on Kafka or an outbox is not sending (alerts, severity 2) |
| [[docs/runbooks/rollback\|Rollback]] | a bad release; host 5xx or `/health` failing (alerts, severity 1 and 2) |
| [[docs/runbooks/db-migrations\|Database migrations]] | expand/contract rules, a failed migrate job |
| [[docs/runbooks/postgres-pitr-restore\|Restore Postgres to a point in time]] | data destroyed or corrupted; also *slow or overloaded database* (Postgres CPU alert, severity 3) |
| [[docs/runbooks/rotate-psp-key\|Rotate the PSP key]] | yearly, after a leak or when someone leaves |
| [[docs/runbooks/security-incident-and-breach-notification\|Security incident and breach notification]] | leaked key, stolen device, unknown access; NY SHIELD Act notices |

## Alerts

Defined in Bicep ([[infra/README|infra]]: `infra/modules/alerts.bicep`, the dashboard in `workbook.bicep`). All go to the action group `ag-coffeeshop-owner`: e-mail, plus SMS to the on-call phone and a Teams channel when those are configured. At night (host scaled to zero, 21:30 to 06:30 New York time from the scale crons) the alert processing rule `apr-coffeeshop-closed-hours` mutes the alerts marked *quiet*.

| Alert rule | Condition | Severity | Quiet at night | Runbook |
|---|---|---|---|---|
| `alert-coffeeshop-payment-failures` | `payments.failed` > 5% of attempts over 10 min, at least 5 attempts | 1 | yes | PSP down |
| `alert-coffeeshop-availability` | `/health` standard test fails from both locations (East US, North Central US; each retries twice), every 10 min | 1 | yes | Rollback |
| `alert-coffeeshop-dlq` | any message into event hub `platform.dlq.v1` (5 min) | 2 | no | DLQ replay |
| `alert-coffeeshop-consumer-lag` | `messaging.consumer.lag_seconds` > 60 (5 min) | 2 | yes | Kafka consumer stuck |
| `alert-coffeeshop-outbox-stuck` | `outbox.oldest_age_seconds` > 60 (5 min) | 2 | yes | Kafka consumer stuck |
| `alert-coffeeshop-host-5xx` | 5xx > 2% of requests over 5 min, at least 20 requests | 2 | yes | Rollback |
| `alert-coffeeshop-auth-spike` | more than 30 requests refused with 401, 403 or 429 in 5 min (T32: a broken client or someone probing) | 3 | yes | Security incident |
| `alert-coffeeshop-postgres-cpu` | CPU > 80% average over 15 min | 3 | no | Restore Postgres (slow database) |
| `alert-coffeeshop-psp-refund-or-reconciliation` | `payments.refunds_failed` or `payments.reconciliation_mismatches` > 0 (15 min) | 3 | no | PSP down |
| `alert-coffeeshop-log-cap-80` | Log Analytics ingestion > 80% of the 0.15 GB daily cap | 2 | no | lower sampling (see [[infra/README\|infra]]) |
| `budget-coffeeshop` | 50/80/100% of $100 actual, 100% forecast | 3 | no | check costs in Cost Management |

### Testing an alert before go-live (acceptance criterion 2)

Each alert fires from a deliberate fault in the Azure environment, and the e-mail and Teams message are saved as evidence (link them in the T31 tracker):

| Alert | Fault |
|---|---|
| Payment failures | With `Psp:Provider=Fake`: 5 card payments on totals ending in `.13` (declined by the fake PSP) |
| DLQ | Produce an invalid JSON message with a known `ce_type` (as in `ConsumerTests.Invalid_json_goes_straight_to_the_dlq`), or `tools/DlqReplay` against a test message |
| Consumer lag | Revoke *Event Hubs Data Receiver* from the host identity for 5 minutes during opening hours (the consumers cannot fetch, so their lag grows) |
| Outbox stuck | Revoke *Event Hubs Data Sender* from the host identity for 5 minutes and create an order |
| Host 5xx | Stop the Postgres server for 5 minutes while the POS is used (also tests availability) |
| Availability | Deactivate the live revision for 10 minutes |
| Postgres CPU | `SELECT count(*) FROM generate_series(1, 1e9);` in three sessions for 15 minutes |
| Refused requests | `infra/scripts/check-edge.sh` with `--burst` (it exceeds the PIN-session limit) or 40 calls without a token |
| Refund / reconciliation | With the fake PSP: refund an order line priced at `x.13` (the fake bank declines it) |

Afterwards undo the fault (role assignments come back with the next Bicep run).

## Who to call

Fill in before go-live (T35). Keep phone numbers out of this repository if it ever becomes public.

| Role | Who | How |
|---|---|---|
| Owner (decides, Stripe admin, Azure owner) | | |
| On-call developer | | |
| Internet provider (and the 4G failover SIM) | | |
| Stripe support | | Dashboard → Help |
| Azure support | | Portal → Help + support |
| Lawyer (breach counsel, T02 B10) | | |
| Accountant | | |

## Incident log

Every incident gets a short entry: start and end time, what customers saw, cause, what was done, follow-ups. Keep it in the owner's shared drive, not in this repository (it may name people).

Related: [[docs/plan/tasks/T31-observability-alerts-runbooks|T31]], [[infra/README|infra]], [[docs/README|docs]].
