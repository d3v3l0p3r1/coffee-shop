# Payments module

Schema `payments` · routes `/api/payments` · consumer group `payments` · switch `Modules:Payments:Enabled`

Charges and refunds. A fake gateway approves every positive amount until Stripe Terminal (T23).

| Endpoint | Purpose |
|---|---|
| `GET /api/payments/by-order/{orderId}` | payment of an order |
| `POST /api/payments/{id}/refund` | refund a succeeded payment |

Consumes `OrderCreated` (consumer group `payments`) and charges it with the fake gateway; publishes `PaymentSucceeded` / `PaymentFailed` to `payments.payment-events.v1`.
