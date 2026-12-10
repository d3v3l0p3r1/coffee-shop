---
tags:
  - type/feature
  - module/payments
  - status/final
  - phase/mvp
aliases:
  - Cash drawer
---

# Payments · Drawers

The cash drawer of each POS register, from opening float to count (task [[docs/plan/tasks/T24-cash-payments-and-drawer|T24]]). Part of [[src/Modules/Payments/README|Payments]]; the day close (T27) reads the closed sessions.

| File | Role |
|---|---|
| `DrawerSession.cs` | `drawer_sessions` (audited): device, opened at/by, opening float, closed at/by, counted, expected, variance, notes; `cash_movements`: `Sale`, `Refund`, `PaidIn`, `PaidOut`, `TipOut`, signed (into the drawer positive) |
| `DrawerContracts.cs` | request bodies and `DrawerSessionResponse` (float, cash sales, paid in, paid out, cash refunds, expected) |
| `DrawerEndpoints.cs` | open (Cashier, the caller's device; one open per store and device), current, get, movements, paid in/out (manager or override, a reason required), close (Manager: expected and variance = counted − expected), reopen (Manager, for paper slips; 409 `day-closed` when the drawer's business day is closed, T27). `LockAsync` takes the session's row lock so a sale and a close never interleave |

Expected cash = opening float + Σ movements. Cash refunds ([[src/Modules/Payments/CoffeeShop.Payments/Features/Refunds/README|Refunds]], T25) write a negative `Refund` movement under the same lock.
