---
tags:
  - type/feature
  - module/payments
  - status/final
  - phase/mvp
aliases:
  - PSP providers
---

# Payments · Providers

The card provider seam (task [[docs/plan/tasks/T23-payments-core-and-card|T23]], decision D10: Stripe Terminal). Part of [[src/Modules/Payments/README|Payments]].

| File | Role |
|---|---|
| `PaymentProvider.cs` | `IPaymentProvider` (`StartTerminalPaymentAsync`, `CancelTerminalActionAsync`, `GetPaymentAsync`, `RefundAsync`, `GetRefundAsync`, `ParseAndVerifyWebhook`), `PspPayment` (status, amount incl. tip, tip, brand, last 4, failure reason), `PspWebhook` (with `PspRefundId` for refund events), `RefundRequest`, `PspRefund` (`Pending`/`Succeeded`/`Failed`, our refund id from the metadata), `PspSignatureException`, `PspException`, `Cents` (decimal ↔ minor units, 2 decimals) |
| `StripeTerminalProvider.cs` | Stripe.net, server-driven: create the `card_present` PaymentIntent (idempotency key `pi-<paymentId>`), `process_payment_intent` on the reader (`process-<paymentId>`), tipping on the reader; `Map(PaymentIntent)`; refunds (`Refunds.CreateAsync` on the PaymentIntent, idempotency key `refund-<refundId>`, `refund_id` metadata; `Map(Refund)`: `succeeded`, `failed`/`canceled`, else pending); webhook check with `EventUtility.ConstructEvent`; refund events `refund.created/updated/failed`, `charge.refund.updated` |
| `FakePaymentProvider.cs` | in-memory PSP: tap after `TapDelay` (real time), signed webhook to `/webhooks/psp/fake`, magic totals `.13` decline, `.14` no answer, `.18` 18 % tip; refunds settle after `TapDelay` with a `refund.updated` webhook, `.13` cents fail (`refund.failed`). Test helpers: `CreateWebhook`, `TrySettleSilently`, `StartedOn` |
| `PspOptions.cs` | section `Psp`: `Provider` (`Fake`/`Stripe`), `Stripe:ApiKey`, `Stripe:WebhookSecret`, `Stripe:WebhookTolerance`, `Fake:TapDelay`, `Fake:WebhookUrl`, `Fake:WebhookSecret` |

Refunds were added with [[docs/plan/tasks/T25-refunds-and-cancellations|T25]].
