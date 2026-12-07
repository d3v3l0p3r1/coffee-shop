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

Consumes `OrderPlaced` (consumer group `payments`), publishes `PaymentCompleted` / `PaymentFailed`.

## Projects

| Project | Role |
|---|---|
| `CoffeeShop.Payments` | implementation; everything `internal` except `PaymentsModule` |
| `CoffeeShop.Payments.Contracts` | public surface for other modules (BCL only) |
| `CoffeeShop.Payments.Tests` | unit tests: `FakePaymentGatewayTests`, `SchemaTests` |

## Key files

| File | Role |
|---|---|
| `PaymentsModule.cs` | module class, endpoints |
| `Payment.cs` | `Payment`, `PaymentStatus`, `PaymentsDbContext` |
| `PaymentGateway.cs` | `IPaymentGateway`, `FakePaymentGateway` (approves positive amounts) |
| `OrderPlacedHandler.cs` | charges the order, publishes `PaymentCompleted` / `PaymentFailed` |

## Wiring

| | |
|---|---|
| Provides queries | none |
| Requires queries | none |
| Consumes | `OrderPlaced` |
| Publishes | `PaymentCompleted`, `PaymentFailed` |

References [[src/BuildingBlocks/CoffeeShop.Modularity/README|Modularity]] and [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]]. Related modules: [[src/Modules/Ordering/README|Ordering]]. Target design: [[docs/plan/tasks/T23-payments-core-and-card|T23]]. Module rules: [[src/Modules/README|Modules]].

Test: `dotnet test --project src/Modules/Payments/CoffeeShop.Payments.Tests`
