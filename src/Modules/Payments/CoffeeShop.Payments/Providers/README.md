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
| `PaymentProvider.cs` | `IPaymentProvider` (`StartTerminalPaymentAsync`, `CancelTerminalActionAsync`, `GetPaymentAsync`, `ParseAndVerifyWebhook`), `PspPayment` (status, amount incl. tip, tip, brand, last 4, failure reason), `PspWebhook`, `PspSignatureException`, `PspException`, `Cents` (decimal ↔ minor units, 2 decimals) |
| `StripeTerminalProvider.cs` | Stripe.net, server-driven: create the `card_present` PaymentIntent (idempotency key `pi-<paymentId>`), `process_payment_intent` on the reader (`process-<paymentId>`), tipping on the reader; `Map(PaymentIntent)`; webhook check with `EventUtility.ConstructEvent` |
| `FakePaymentProvider.cs` | in-memory PSP: tap after `TapDelay` (real time), signed webhook to `/webhooks/psp/fake`, magic totals `.13` decline, `.14` no answer, `.18` 18 % tip. Test helpers: `CreateWebhook`, `TrySettleSilently`, `StartedOn` |
| `PspOptions.cs` | section `Psp`: `Provider` (`Fake`/`Stripe`), `Stripe:ApiKey`, `Stripe:WebhookSecret`, `Stripe:WebhookTolerance`, `Fake:TapDelay`, `Fake:WebhookUrl`, `Fake:WebhookSecret` |

Refunds (`RefundAsync`) join the interface with T25.
