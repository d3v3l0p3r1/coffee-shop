# T34 · Backups, restore test and data retention

**Phase:** 4 · **Estimate:** S–M

## Goal
We can restore any module's data to a point in time, we have proven it, and data is kept exactly as long as the law and the plan require (and personal data no longer).

## Plan refs
§8.3 (backups 7–35 days, PITR), §8.4 (soft/hard delete), §10.1 (records 3+ years → 7 years), §11 (monthly restore test, Capture history), §15 phase 4 exit ("restore test done"), R9.

## Depends on
T11, T32, T26 (receipt blob lifecycle).

## Scope
**In:** backup configuration check, restore procedure and rehearsal, retention matrix and jobs, monthly restore test reminder.
**Out:** Capture to Data Lake (T39).

## Design

### Retention matrix
| Data | Where | Keep | Mechanism |
|---|---|---|---|
| Orders, lines, payments, refunds, receipts, Z reports, tax reports | ordering, payments DBs | 7 years | no purge; yearly review |
| Receipt PDFs | blob `receipts` | 7 years | lifecycle policy (T26) |
| Barista tickets | barista schema | 7 days | purge job (T19) |
| `ticket_label` (cup names) | ordering schema | 2 days | nulling job (T18) |
| Outbox sent rows / inbox rows | every DB | 7 / 30 days | cleanup jobs (T09) |
| Stock ledger | inventory schema | 7 years | none |
| Loyalty personal data | loyalty schema | until deletion request or 24 months inactivity **(spec choice, confirm)** | T36 |
| Logs / traces | Log Analytics | 30 d Dev / 90 d Prod | workspace retention |
| Postgres backups | Azure | 35 days Prod | server setting |

### Restore procedure (`docs/runbooks/postgres-pitr-restore.md`)
PITR creates a **new server**; restore to time T → verify → either point the host's connection string to the new server (whole database) or `pg_dump --schema=<module>`/`pg_restore` one module's schema back. Document both, including Entra role re-creation and outbox handling (events already sent are not re-sent; consumers' inbox prevents duplicates if replayed).

## Acceptance criteria
1. PITR of Prod (or prod-like Dev) restored to a new server in < 1 hour; the `payments` schema data checked against a known row count/time.
2. The single-DB restore path is rehearsed once.
3. Retention jobs from T09, T18, T19 run in Prod (evidence in logs).
4. A recurring monthly restore-test task is scheduled (calendar + checklist).
