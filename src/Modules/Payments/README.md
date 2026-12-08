---
tags:
  - type/module
  - module/payments
  - status/scaffold
  - phase/mvp
aliases:
  - Payments module
---

# Payments module

Schema `payments` · routes `/api/payments` · consumer group `payments` · switch `Modules:Payments:Enabled`

Charges and refunds. A fake gateway approves every positive amount until Stripe Terminal (T23).

| Endpoint | Purpose |
|---|---|
| `GET /api/payments/by-order/{orderId}` | payment of an order |
| `POST /api/payments/{id}/refund` | refund a succeeded payment |
| `POST /api/payments/dev/simulate-success` | **Development only** (`Payments:EnableDevStub=true`, T20; the host refuses to start with it elsewhere): Cashier; `{ orderId, method }` pays an order of the caller's store with the fake gateway and publishes `PaymentSucceeded` (waits up to 5 s for `OrderCreated`); repeating it answers the same payment. Removed when T23/T24 bring card and cash |
| `POST /webhooks/psp/{provider}` | anonymous, no CORS, body ≤ 1 MB (`ExtraRoutePrefixes`); answers 501 until Stripe webhooks and signature checks (T23) |

Consumes `OrderCreated` (consumer group `payments`) and charges it with the fake gateway (with the dev stub on, it only records the payment as Pending and the POS pays through the stub); publishes `PaymentSucceeded` / `PaymentFailed` to `payments.payment-events.v1`.

## Projects

| Project | Role |
|---|---|
| `CoffeeShop.Payments` | implementation; everything `internal` except `PaymentsModule` |
| `CoffeeShop.Payments.Contracts` | public surface for other modules (BCL + Messaging.Abstractions only); `Events/PaymentEvents.cs`: `PaymentSucceeded`, `PaymentFailed`, `RefundIssued`, `ReceiptIssued` on `payments.payment-events.v1` |
| `CoffeeShop.Payments.Tests` | unit tests: `FakePaymentGatewayTests`, `SchemaTests` |

## Key files

| File | Role |
|---|---|
| `PaymentsModule.cs` | module class, endpoints |
| `Payment.cs` | `Payment` (with `StoreId`), `PaymentStatus`, `PaymentsDbContext` |
| `PaymentGateway.cs` | `IPaymentGateway`, `FakePaymentGateway` (approves positive amounts) |
| `OrderCreatedHandler.cs` | charges the order, publishes `PaymentSucceeded` / `PaymentFailed` |
| `DevPaymentStub.cs` | `PaymentsOptions` (section `Payments`, `EnableDevStub`) and the Development payment endpoint |

## Wiring

| | |
|---|---|
| Provides queries | none |
| Requires queries | none |
| Consumes | `OrderCreated` |
| Publishes | `PaymentSucceeded`, `PaymentFailed` (`RefundIssued`, `ReceiptIssued` from T23–T25) |

References [[src/BuildingBlocks/CoffeeShop.Modularity/README|Modularity]] and [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]]. Related modules: [[src/Modules/Ordering/README|Ordering]]. Target design: [[docs/plan/tasks/T23-payments-core-and-card|T23]]. Module rules: [[src/Modules/README|Modules]].

Test: `dotnet test --project src/Modules/Payments/CoffeeShop.Payments.Tests`
