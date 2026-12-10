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
| `StoreReplica.cs` | `store_replicas`: time zone and business day start (for snapshot business dates), `cash_rounding_increment` and `cash_max_bill` (T24; defaults 0.05 and 100.00), the full `StoreSettingsChanged` in `payload` (certificate of authority, receipt footer for T26); `BusinessDateOf`, `Window`/`WindowOf` (the UTC window of a business date, from the day start local time to the next; across a clock change it is 23 or 25 hours; T27) |
| `StoreSettingsChangedHandler.cs` | one SQL upsert, applied only when the version is newer |

No snapshot-topic bootstrap yet: the consumer reads `catalog.menu-events.v1` from the earliest offset (7-day retention). Until a store's settings arrive, cash uses the default 0.05 increment (the NYC rule).
