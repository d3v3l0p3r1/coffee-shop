---
tags:
  - type/feature
  - module/payments
  - status/final
  - phase/mvp
aliases:
  - Card readers
---

# Payments · Terminals

The store's card readers (task [[docs/plan/tasks/T23-payments-core-and-card|T23]]). Part of [[src/Modules/Payments/README|Payments]].

| File | Role |
|---|---|
| `Terminal.cs` | `terminals` (audited): PSP reader id (unique), label, paired POS device (Entra object id), active |
| `TerminalEndpoints.cs` | `GET /api/payments/terminals` (Cashier, with `isPairedWithMe`), `POST` and `PUT /{id}` (Manager) |

The POS picks the reader paired with it, or the store's only reader. Registering a Stripe reader itself (registration code, location) is done in the Stripe dashboard; here only its `tmr_…` id is stored. A back-office page for readers is not built yet (API only).
