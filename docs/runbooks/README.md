---
tags:
  - type/docs
  - docs/runbooks
aliases:
  - Runbooks
---

# Runbooks

Operational procedures (deploy, rollback, DLQ replay, restore, outage fallbacks). Added by the task that introduces the procedure; alerts and the index arrive in T31.

| Runbook | When |
|---|---|
| [[docs/runbooks/dlq-replay\|DLQ replay]] | messages in `platform.dlq.v1` after a fix |
| [[docs/runbooks/rollback\|Rollback]] | a bad release: switch traffic back to the previous revision |
| [[docs/runbooks/db-migrations\|Database migrations]] | expand/contract rules, a failed migrate job, restore |

Related: [[docs/plan/tasks/T31-observability-alerts-runbooks|T31]], [[docs/README|docs]].
