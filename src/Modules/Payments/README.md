---
tags:
  - type/module
  - module/payments
  - status/in-progress
  - phase/mvp
aliases:
  - Payments module
---

# Payments module

Schema `payments` · routes `/api/payments` and `/webhooks/psp/{provider}` · consumer group `payments` · switch `Modules:Payments:Enabled`

Card payments on the store's readers through the PSP (Stripe Terminal, server-driven, task [[docs/plan/tasks/T23-payments-core-and-card|T23]]). The cashier starts a payment from the POS, the customer picks a tip and taps on the reader, the PSP confirms with a signed webhook, and Payments publishes `PaymentSucceeded` or `PaymentFailed`. Card data never reaches our systems: only the PSP reference, brand and last 4. Cash ([[docs/plan/tasks/T24-cash-payments-and-drawer|T24]]) is taken at the counter into the register's drawer, rounded down to the nickel, and never calls the PSP. Refunds T25, receipts T26, day close T27.

## API

| Method and path | Role | Notes |
|---|---|---|
| `GET /api/payments/terminals` | Cashier | the store's active readers; `isPairedWithMe` marks the calling device's own (managers also see inactive ones) |
| `POST /api/payments/terminals`, `PUT …/terminals/{id}` | Manager | register or change a reader `{ pspReaderId, label, pairedDeviceId?, isActive }` (audited; a reader id twice → 409) |
| `POST /api/payments/terminal-payments` | Cashier | `{ paymentId, orderId, terminalId }` → 202 with the payment (`Processing`). Idempotent on `paymentId` (also the PSP idempotency key). 409 `type=https://coffeeshop/problems/order-not-ready` with `Retry-After: 1` until `OrderCreated` has arrived; 409 when the order is not open, already paid or has a payment on a reader |
| `POST /api/payments/terminal-payments/{id}/cancel` | Cashier | stops the reader → `Cancelled`, `PaymentFailed{CancelledAtTerminal, Retryable}`; 409 if the customer paid first |
| `GET /api/payments/payments/{id}`, `GET /api/payments/payments?orderId=` | Cashier | status, amounts, tip, brand and last 4, failure reason |
| `POST /webhooks/psp/{provider}` | anonymous | no CORS, ≤ 1 MB. Signature checked (400 and a warning when wrong), stored by event id (a replay changes nothing), payment state read from the PSP and applied in the same transaction |
| `POST /api/payments/cash-payments` | Cashier | `{ paymentId, orderId, amountTendered, tipAmount = 0, recordedAt?, drawerSessionId? }` → 201 `Succeeded` with `amountCollected` = total rounded down to the store's increment, `roundingAdjustment`, `cashTendered`, `changeGiven` = tendered − cash due − tip. Idempotent on `paymentId`. 400 when tendered < cash due or tip > change; 409 `order-not-ready` (as for cards), 409 `type=https://coffeeshop/problems/drawer-closed` without an open drawer. `recordedAt` (manager or override, ≤ 72 h): a paper slip from an outage, dated at that time, its business date moved to that day |
| `POST /api/payments/drawer-sessions` | Cashier | open the calling device's drawer `{ id, openingFloat }` → 201; idempotent on `id`; a second open drawer on the device → 409 |
| `GET /api/payments/drawer-sessions/current` | Cashier | the device's open drawer: float, cash sales, paid in/out, `expected` (float + Σ movements); 404 when none |
| `GET /api/payments/drawer-sessions/{id}`, `…/{id}/movements` | Cashier | a session and its cash movements |
| `POST /api/payments/drawer-sessions/{id}/movements` | Cashier + manager or override | `{ id?, type: PaidIn \| PaidOut, amount, reason }` (paid out is stored negative) |
| `POST /api/payments/drawer-sessions/{id}/close` | Manager | `{ countedAmount, notes }` → `expectedAmount`, `variance` = counted − expected (feeds T27) |
| `POST /api/payments/drawer-sessions/{id}/reopen` | Manager | a closed drawer again, to enter paper slips of that day (it must be counted again) |

## Flow

1. `OrderCreated` → `order_snapshots` (Open, amount due, tax breakdown, business date in the store's time zone).
2. Start: payment `Initiated` → provider creates the payment and hands it to the reader → `Processing`.
3. Webhook → `PaymentSettlement`: succeeded → `Succeeded`, `amount_collected` = amount − tip, snapshot Paid, `PaymentSucceeded`; failed or cancelled at the reader → `Failed`/`Cancelled`, `PaymentFailed` (the order stays Pending: retry with a new payment id, or cash).
4. `CardPaymentMonitor` every 30 s: payments open for more than 90 s are read from the PSP (a lost webhook is settled); still waiting → `Failed{Timeout}` is saved, then the reader is cancelled (a success in between is still recorded).
5. `OrderCancelled` → snapshot Cancelled, a payment on a reader is stopped. A paid order's refund is T25 (logged for now).
6. Cash: `POST /cash-payments` checks the snapshot and the drawer (row lock, so a close never interleaves with a sale), writes the payment `Succeeded`, a `Sale` cash movement of cash due + tip, the snapshot Paid and `PaymentSucceeded{Method=Cash}` in one transaction. Ordering accepts `AmountCollected + RoundingAdjustment` as the full total.

The PSP is the source of truth: a success that arrives after a timeout or cancel is still recorded as paid.

## PSP

`Psp:Provider` = `Fake` (default; Aspire, tests, Azure before go-live) or `Stripe`.

| Provider | |
|---|---|
| `StripeTerminalProvider` | Stripe.net 53, API `2026-11-18.endive`: PaymentIntent with `allowed_payment_method_types=[card_present]` (the old `payment_method_types` is gone since 2026-09-30), idempotency key = payment id, then `process_payment_intent` on the reader with on-reader tipping (tip suggestions live in the location's Terminal configuration). Tip from `amount_details.tip.amount`, card from the expanded `latest_charge`. Webhooks: `payment_intent.succeeded/payment_failed/canceled`, `terminal.reader.action_succeeded/action_failed`, verified with `Psp:Stripe:WebhookSecret` (5 min tolerance) |
| `FakePaymentProvider` | the customer taps after `Psp:Fake:TapDelay` (2 s), then the fake posts a signed webhook (`Fake-Signature`, HMAC-SHA256) to this host. Magic totals: cents `.13` declined, `.14` never answers (timeout), `.18` adds an 18 % tip; otherwise paid by Visa 4242 |

Keys: `Psp:Stripe:ApiKey` and `Psp:Stripe:WebhookSecret` come from Key Vault (secrets `Psp--Stripe--ApiKey`, `Psp--Stripe--WebhookSecret`; the host loads only `Psp--` secrets, see [[src/Host/CoffeeShop.Host/README|Host]]). With `Psp:Provider=Stripe` and a key missing the host does not start. Stripe contract tests against test mode (nightly) are not set up yet.

PCI: no PAN, track data or CVV anywhere; webhook rows keep ids and the type only, never the PSP body. Target SAQ to confirm with Stripe (likely SAQ B-IP or P2PE with Stripe's smart readers).

## Data (`payments` schema, kept 7 years)

`order_snapshots` (pk order id), `terminals` (audited), `payments` (UUIDv7 from the POS; at most one Initiated/Processing/Succeeded per order: partial unique index; unique `psp_reference`; cash: `rounding_adjustment`, `cash_tendered`, `change_given`, `drawer_session_id`), `drawer_sessions` (audited; one open per store and device: partial unique index), `cash_movements` (`Sale`, `Refund`, `PaidIn`, `PaidOut`, `TipOut`; signed, into the drawer positive), `store_replicas` (from `StoreSettingsChanged`, newer version wins; time zone, business day start, `cash_rounding_increment`, `cash_max_bill`), `psp_webhook_events` (pk event id), `audit_log`, `outbox_messages`, `processed_messages`.

## Projects

| Project | Role |
|---|---|
| `CoffeeShop.Payments` | implementation; everything `internal` except `PaymentsModule` |
| `CoffeeShop.Payments.Contracts` | `Events/PaymentEvents.cs`: `PaymentSucceeded`, `PaymentFailed`, `RefundIssued`, `ReceiptIssued` on `payments.payment-events.v1` |
| `CoffeeShop.Payments.Tests` | unit: `ProviderTests` (cents, Stripe signatures and mapping, business date), `SchemaTests`; `CashRoundingTests` (every cents value); Integration (Docker): `CardPaymentTests` and `CashPaymentTests` (rounding, change and tip, overtip, drawer lifecycle, expected and variance, no PSP, paper slips) on `PaymentsApp` (host with only Payments, Postgres container, fake Entra, fake PSP whose webhooks reach the host in memory, log capture) |

## Key files

| Path | Role |
|---|---|
| `PaymentsModule.cs` | registration, provider choice, consumer, endpoints |
| `PaymentsOptions.cs` | section `Payments`: `CardTimeout` (90 s), `MonitorInterval` (30 s), `PaperSlipWindow` (72 h) |
| `Persistence/PaymentsDbContext.cs` | tables and indexes; migrations in `Persistence/Migrations` |
| `Providers/` | [[src/Modules/Payments/CoffeeShop.Payments/Providers/README\|Providers]]: `IPaymentProvider`, Stripe, fake, `PspOptions`, `Cents` |
| `Features/CardPayments/` | [[src/Modules/Payments/CoffeeShop.Payments/Features/CardPayments/README\|CardPayments]]: payment model, endpoints, webhook, settlement, monitor |
| `Features/Orders/` | [[src/Modules/Payments/CoffeeShop.Payments/Features/Orders/README\|Orders]]: order snapshots and Ordering's events |
| `Features/Stores/` | [[src/Modules/Payments/CoffeeShop.Payments/Features/Stores/README\|Stores]]: store replica |
| `Features/Terminals/` | [[src/Modules/Payments/CoffeeShop.Payments/Features/Terminals/README\|Terminals]]: reader registry |
| `Features/CashPayments/` | [[src/Modules/Payments/CoffeeShop.Payments/Features/CashPayments/README\|CashPayments]]: cash endpoint and rounding |
| `Features/Drawers/` | [[src/Modules/Payments/CoffeeShop.Payments/Features/Drawers/README\|Drawers]]: drawer sessions and cash movements |

## Wiring

| | |
|---|---|
| Provides queries | none |
| Requires queries | none |
| Consumes | `OrderCreated`, `OrderCancelled` (`ordering.order-events.v1`), `StoreSettingsChanged` (`catalog.menu-events.v1`) |
| Publishes | `PaymentSucceeded`, `PaymentFailed` (`RefundIssued`, `ReceiptIssued` from T25–T26) |

References [[src/BuildingBlocks/CoffeeShop.Modularity/README|Modularity]], [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]], [[src/BuildingBlocks/CoffeeShop.Persistence/README|Persistence]], [[src/BuildingBlocks/CoffeeShop.Security/README|Security]], Ordering and Catalog `.Contracts`. Related: [[src/Modules/Ordering/README|Ordering]], the POS card flow in [[src/Web/CoffeeShop.Pos/README|Pos]]. Module rules: [[src/Modules/README|Modules]].

Test: `dotnet test --project src/Modules/Payments/CoffeeShop.Payments.Tests` (Integration tests need Docker)
