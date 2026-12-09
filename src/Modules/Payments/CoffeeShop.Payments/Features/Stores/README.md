---
tags:
  - type/feature
  - module/payments
  - status/final
  - phase/mvp
aliases:
  - Payments store replica
---

# Payments · Stores

Payments' copy of the store settings (task [[docs/plan/tasks/T23-payments-core-and-card|T23]]). Part of [[src/Modules/Payments/README|Payments]].

| File | Role |
|---|---|
| `StoreReplica.cs` | `store_replicas`: time zone and business day start (for snapshot business dates), the full `StoreSettingsChanged` in `payload` (cash rules, certificate of authority, receipt footer for T24 and T26); `BusinessDateOf` |
| `StoreSettingsChangedHandler.cs` | one SQL upsert, applied only when the version is newer |

No snapshot-topic bootstrap yet: the consumer reads `catalog.menu-events.v1` from the earliest offset (7-day retention). T24 adds the bootstrap if the cash rules need it.
