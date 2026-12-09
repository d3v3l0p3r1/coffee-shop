---
tags:
  - type/feature
  - module/payments
  - status/final
  - phase/mvp
aliases:
  - Refunds
---

# Payments · Refunds

Money given back for an order (task [[docs/plan/tasks/T25-refunds-and-cancellations|T25]]): the whole order or some lines, by card through the PSP or in cash from the register's drawer, issued by a manager or automatically when a paid order is cancelled. Part of [[src/Modules/Payments/README|Payments]]; `RefundIssued` feeds the tax report (T27) and loyalty reversal (T36).

| File | Role |
|---|---|
| `Refund.cs` | `refunds` (audited, store-scoped): payment, method, `RefundStatus` (`Pending`, `Succeeded`, `Failed`), `Amount` (order money with tax), `TaxRefunded`, `TipRefunded` (on top), lines (jsonb), `ByLine`, reason, PSP refund id, issuer, approver, drawer session, `IsAutomatic`, failure message |
| `RefundCalculator.cs` | pure amount and tax rules (below); `RefundCalculation` is the amounts or a 400/409 reason |
| `RefundService.cs` | locks the payment row and calculates against earlier refunds, creates the row, sends a card refund to the PSP and applies its answer, pays a cash refund out of a drawer, publishes `RefundIssued` on `Succeeded`; `AutomaticRefundId(orderId)` (SHA-256 of the order id) |
| `RefundEndpoints.cs` | `POST /refunds` (manager or override; owner rules), `GET /refunds?orderId=\|status=` (Cashier), `POST /refunds/{id}/complete` (manager or override: pay out a pending cash refund); `IsOwner` reads the role or the override token's `override_role` |
| `RefundContracts.cs` | `RefundRequestBody`, `RefundResponse` |

## Amount rules

- **Full** (`lines` null): what is left of the money collected (cash: the rounded amount actually taken) and of the order's tax; every remaining unit is recorded.
- **Lines**: `lineTotal × qty / lineQty` to the cent, counted cumulatively (refunding 3 muffins one by one gives 3.33, 3.34, 3.33); tax = round half up (Σ refunded **taxable** amounts × order tax rate), capped at the tax left. A line refund over the amount left by no more than the cash rounding adjustment is trimmed to what is left.
- **Tip**: only when `refundTip` (an automatic refund always gives it back).
- **Cap**: refunds (pending and succeeded; failed ones do not count) never add up to more than collected + tip: 409. Units refunded per line never exceed the units ordered.
- **Owner** (design choice, `Payments:RefundOwnerAbove` 100.00 and `RefundOwnerAfter` 90 days): above the limit with the tip, after the window, or cash for a card payment. A card refund of a cash payment is not possible (400).

## Card and cash

- Card: the row is saved and the PSP asked in one transaction holding the payment's lock; a PSP error rolls back (502, the same id can be sent again: it is the idempotency key). The PSP answers `Pending` (Stripe) or a final state; the refund webhook settles a pending one. A refund that fails after it succeeded is logged as an error (T31 alerts).
- Cash: needs the device's open drawer (409 `drawer-closed`), writes a negative `Refund` cash movement and succeeds at once.
- Automatic (`OrderCancelled{WasPaid}`, [[src/Modules/Payments/CoffeeShop.Payments/Features/Orders/README|Orders]]): full refund with the system as issuer; card through the PSP (an error retries the message), cash `Pending` until a manager pays it out on the POS drawer page.
