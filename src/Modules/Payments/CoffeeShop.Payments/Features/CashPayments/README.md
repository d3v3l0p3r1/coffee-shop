---
tags:
  - type/feature
  - module/payments
  - status/final
  - phase/mvp
aliases:
  - Cash payments
---

# Payments · CashPayments

Cash at the counter (task [[docs/plan/tasks/T24-cash-payments-and-drawer|T24]]; NYC and NY State require shops to take cash). Part of [[src/Modules/Payments/README|Payments]].

| File | Role |
|---|---|
| `CashRounding.cs` | the cash due is the total rounded **down** to the store's increment (`cash_rounding_increment`, 0.05): 20.53 → 20.50, adjustment 0.03. Never up; cards are not rounded |
| `CashPaymentEndpoints.cs` | `POST /api/payments/cash-payments`: checks the order snapshot (409 `order-not-ready` with `Retry-After`), a card payment on a reader (409), the amounts (400), the drawer (409 `drawer-closed`), the business day (409 `day-closed` when its Z report is in force, T27), then writes the payment `Succeeded`, a `Sale` movement (cash due + tip), the snapshot Paid and `PaymentSucceeded{Method=Cash}` in one transaction under the drawer's row lock. Idempotent on `paymentId` |

No PSP or other system is called, so cash works when the card flow is down (`CashPaymentTests` turns the fake PSP off).

Paper slips after an outage: a manager (role or override token) sends `recordedAt` (≤ `Payments:PaperSlipWindow`, 72 h) with the order (Ordering prices it at that time and completes it without a barista ticket) and with the cash payment. The payment, its cash movement and `PaymentSucceeded` carry that time; the order snapshot's business date moves to that day. `drawerSessionId` picks another drawer of the store (reopen a closed one first); without it the device's open drawer is used.
