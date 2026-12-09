---
tags:
  - type/feature
  - module/payments
  - status/final
  - phase/mvp
aliases:
  - Payments order snapshots
---

# Payments · Orders

What Payments knows of an order (task [[docs/plan/tasks/T23-payments-core-and-card|T23]]). Part of [[src/Modules/Payments/README|Payments]].

| File | Role |
|---|---|
| `OrderSnapshot.cs` | `order_snapshots`: number, business date, channel, mode, lines (jsonb), subtotal, discount, taxable and exempt subtotals, tax rate and total, total, status `Open`/`Paid`/`Cancelled` |
| `OrderEventHandlers.cs` | `OrderCreated` → snapshot (once); `OrderCancelled` → snapshot Cancelled, a payment on a reader stopped (`PaymentFailed{CancelledAtTerminal}`); `WasPaid` → automatic full refund through `RefundService` (card via the PSP, cash `Pending` for a drawer; see [[src/Modules/Payments/CoffeeShop.Payments/Features/Refunds/README\|Refunds]]) |
