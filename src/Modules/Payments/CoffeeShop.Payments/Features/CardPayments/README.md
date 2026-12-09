---
tags:
  - type/feature
  - module/payments
  - status/final
  - phase/mvp
aliases:
  - Card payments
---

# Payments · CardPayments

Card payments on a reader, the payment read API and the PSP webhook (task [[docs/plan/tasks/T23-payments-core-and-card|T23]]). Part of [[src/Modules/Payments/README|Payments]].

| File | Role |
|---|---|
| `Payment.cs` | `Payment` (store-scoped, `xmin`), `PaymentStatus` (`Initiated`, `Processing`, `Succeeded`, `Failed`, `Cancelled`), `PspWebhookEvent` |
| `CardPaymentEndpoints.cs` | `POST /terminal-payments` (start, idempotent, `order-not-ready` + `Retry-After`), `POST /terminal-payments/{id}/cancel`, `GET /payments/{id}`, `GET /payments?orderId=` |
| `PaymentResponse.cs` | request and response records (no PSP or reader ids to the POS) |
| `WebhookEndpoint.cs` | `POST /webhooks/psp/{provider}`: verify, store by event id, read the PSP, settle, one transaction. Refund events: the refund is read from the PSP and applied by `RefundService` (found by PSP refund id or our id from the metadata) |
| `PaymentSettlement.cs` | applies the PSP's state: success (tip, brand, last 4, snapshot Paid, `PaymentSucceeded`) or failure (`PaymentFailed`); a late success is still recorded |
| `CardPaymentMonitor.cs` | background job: open payments older than 90 s → read the PSP; still open → `Failed{Timeout}` saved first, then the reader cancelled (a success in between still wins). `RunOnceAsync` for tests |
