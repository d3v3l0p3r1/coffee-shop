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

Card payments on the store's readers through the PSP (Stripe Terminal, server-driven, task [[docs/plan/tasks/T23-payments-core-and-card|T23]]). The cashier starts a payment from the POS, the customer picks a tip and taps on the reader, the PSP confirms with a signed webhook, and Payments publishes `PaymentSucceeded` or `PaymentFailed`. Card data never reaches our systems: only the PSP reference, brand and last 4. Cash ([[docs/plan/tasks/T24-cash-payments-and-drawer|T24]]) is taken at the counter into the register's drawer, rounded down to the nickel, and never calls the PSP. Refunds ([[docs/plan/tasks/T25-refunds-and-cancellations|T25]]) give back a whole order or some lines, by card through the PSP or cash from the drawer, and a cancelled paid order is refunded automatically; `RefundIssued` carries the tax refunded. Every sale and refund gets a receipt ([[docs/plan/tasks/T26-receipts|T26]]): numbered per store and year without gaps, kept as JSON and PDF, printed on the POS or emailed (the address is never stored). At the end of the day a manager closes it ([[docs/plan/tasks/T27-day-close-z-report|T27]]): the Z report (sales, tax, payments, tips per staff, refunds, drawers, cards against the PSP) is kept as it was, and tips are exported for payroll. Each quarter the sales tax report ([[docs/plan/tasks/T28-quarterly-sales-tax-report|T28]]) sums the closed Z reports for the accountant's ST-100.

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
| `POST /api/payments/refunds` | Manager or override | `{ refundId, orderId, lines?: [{ lineId, quantity }], refundTip, reason, method? }` → 201. `lines` null = everything left. Idempotent on `refundId` (also the PSP idempotency key). Card: `Pending` until the PSP's refund webhook (or `Succeeded`/`Failed` at once); 502 when the PSP cannot be reached (nothing saved, send the same id again). Cash: paid out of the device's open drawer (409 `drawer-closed` without one), `Succeeded` at once. 409 when more than is left; 403 without a manager, or without an **owner** for a refund over $100 (with the tip), of a payment older than 90 days, or in cash for a card payment; 400 for a card refund of a cash payment |
| `GET /api/payments/receipts/{orderId}`, `POST …/receipts/{orderId}/deliver`, `GET /api/payments/receipt-files/{id}` | Cashier | receipts of an order, print or email one, the PDF; see [[src/Modules/Payments/CoffeeShop.Payments/Features/Receipts/README\|Receipts]] |
| `GET /api/payments/day-closes/preview`, `POST /api/payments/day-closes`, `POST …/{id}/reopen`, `GET /api/payments/day-closes`, `GET …/{id}`, `GET …/{id}.pdf`, `GET /api/payments/exports/tips` | Manager (reopen: Owner) | X and Z reports, history, PDF, tips CSV; see [[src/Modules/Payments/CoffeeShop.Payments/Features/DayClose/README\|Day close]] |
| `GET /api/payments/reports/sales-tax`, `GET …/signoffs`, `POST …/signoffs` | Manager (sign-off: Owner) | quarterly sales tax figures as JSON, CSV or PDF; the accountant's review; see [[src/Modules/Payments/CoffeeShop.Payments/Features/SalesTax/README\|Sales tax report]] |
| `GET /api/payments/refunds?orderId=` or `?status=Pending` | Cashier | an order's refunds; pending ones (cash refunds of cancelled paid orders waiting for a drawer) |
| `POST /api/payments/refunds/{id}/complete` | Manager or override | pays a pending cash refund out of the device's open drawer; idempotent |

## Flow

1. `OrderCreated` → `order_snapshots` (Open, amount due, tax breakdown, business date in the store's time zone).
2. Start: payment `Initiated` → provider creates the payment and hands it to the reader → `Processing`.
3. Webhook → `PaymentSettlement`: succeeded → `Succeeded`, `amount_collected` = amount − tip, snapshot Paid, `PaymentSucceeded`; failed or cancelled at the reader → `Failed`/`Cancelled`, `PaymentFailed` (the order stays Pending: retry with a new payment id, or cash).
4. `CardPaymentMonitor` every 30 s: payments open for more than 90 s are read from the PSP (a lost webhook is settled); still waiting → `Failed{Timeout}` is saved, then the reader is cancelled (a success in between is still recorded).
5. `OrderCancelled` → snapshot Cancelled, a payment on a reader is stopped. `WasPaid` → an automatic full refund, tip included, with an id derived from the order id (a redelivery finds it): card through the PSP (a PSP error throws, so the message is retried), cash as a `Pending` refund that a manager pays out from a drawer on the POS.
6. Cash: `POST /cash-payments` checks the snapshot and the drawer (row lock, so a close never interleaves with a sale), writes the payment `Succeeded`, a `Sale` cash movement of cash due + tip, the snapshot Paid and `PaymentSucceeded{Method=Cash}` in one transaction. Ordering accepts `AmountCollected + RoundingAdjustment` as the full total.
8. Receipt: in the same transaction as a payment's success or a refund's, the next receipt number is taken and the document saved; `ReceiptIssued` is published; the PDF follows from the worker.
9. Day close: a manager closes the business day once its drawers are counted and no card payment is on a reader; the Z report is stored and the day refuses dated cash sales and drawer reopens until an owner reopens it.
7. Refund: the payment's row is locked, the amounts are worked out against the refunds already made (failed ones do not count), the refund is saved with the issuer (`StaffId`) and approver (override manager, or the issuer), then the PSP is asked (card) or the drawer gets a negative `Refund` movement (cash). `RefundIssued` when it reaches `Succeeded`; refund webhooks (`refund.updated`, `refund.failed`, …) read the refund from the PSP and apply it.

Refund amounts ([[src/Modules/Payments/CoffeeShop.Payments/Features/Refunds/README|Refunds]]): full = what is left of the money collected (cash: the rounded amount) and of the order's tax; line = `lineTotal × qty / lineQty` to the cent plus the tax on the refunded **taxable** lines (half up). Never more than collected + tip.

The PSP is the source of truth: a success that arrives after a timeout or cancel is still recorded as paid.

## PSP

`Psp:Provider` = `Fake` (default; Aspire, tests, Azure before go-live) or `Stripe`.

| Provider | |
|---|---|
| `StripeTerminalProvider` | Stripe.net 53, API `2026-11-18.endive`: PaymentIntent with `allowed_payment_method_types=[card_present]` (the old `payment_method_types` is gone since 2026-09-30), idempotency key = payment id, then `process_payment_intent` on the reader with on-reader tipping (tip suggestions live in the location's Terminal configuration). Tip from `amount_details.tip.amount`, card from the expanded `latest_charge`. Refunds: `Refund` on the PaymentIntent, idempotency key `refund-{id}`, our id in the metadata. Webhooks: `payment_intent.succeeded/payment_failed/canceled`, `terminal.reader.action_succeeded/action_failed`, `refund.created/updated/failed`, `charge.refund.updated`, verified with `Psp:Stripe:WebhookSecret` (5 min tolerance) |
| `FakePaymentProvider` | the customer taps after `Psp:Fake:TapDelay` (2 s), then the fake posts a signed webhook (`Fake-Signature`, HMAC-SHA256) to this host. Magic totals: cents `.13` declined, `.14` never answers (timeout), `.18` adds an 18 % tip; otherwise paid by Visa 4242. Refunds succeed after the same delay (`refund.updated` webhook); a refund of `.13` cents fails (`refund.failed`) |

Keys: `Psp:Stripe:ApiKey` and `Psp:Stripe:WebhookSecret` come from Key Vault (secrets `Psp--Stripe--ApiKey`, `Psp--Stripe--WebhookSecret`; the host loads only `Psp--` secrets, see [[src/Host/CoffeeShop.Host/README|Host]]). With `Psp:Provider=Stripe` and a key missing the host does not start. Stripe contract tests against test mode (nightly) are not set up yet.

PCI: no PAN, track data or CVV anywhere; webhook rows keep ids and the type only, never the PSP body. Target SAQ to confirm with Stripe (likely SAQ B-IP or P2PE with Stripe's smart readers).

## Metrics (T31)

Meter `CoffeeShop.Payments` (`PaymentsMetrics.cs`): `payments.succeeded` (tag `method`) and `payments.failed` (tags `method`, `reason`; a cancel on the POS or by an order cancel is not counted) feed the payment success rate and the *payment failures > 5%* alert; `payments.refunds_failed` (the PSP failed a card refund) and `payments.reconciliation_mismatches` (a day closed with card totals that differ from the PSP; previews do not count) feed a severity 3 alert. Runbook: [[docs/runbooks/psp-down|PSP down]].

## Data (`payments` schema, kept 7 years)

`order_snapshots` (pk order id), `terminals` (audited), `payments` (UUIDv7 from the POS; at most one Initiated/Processing/Succeeded per order: partial unique index; unique `psp_reference`; cash: `rounding_adjustment`, `cash_tendered`, `change_given`, `drawer_session_id`), `drawer_sessions` (audited; one open per store and device: partial unique index), `cash_movements` (`Sale`, `Refund`, `PaidIn`, `PaidOut`, `TipOut`; signed, into the drawer positive), `store_replicas` (from `StoreSettingsChanged`, newer version wins; time zone, business day start, `cash_rounding_increment`, `cash_max_bill`), `refunds` (audited; client id; amount with tax, tax refunded, tip refunded, lines jsonb, reason, PSP refund id (unique), issuer, approver, drawer session, automatic flag), `receipts` (number unique per store; one sale receipt per payment, one per refund; document jsonb, PDF path, delivery), `receipt_counters`, `sales_tax_signoffs` (audited; the accountant's review of a period), `day_closes` (audited; one `Closed` per store and day, superseded versions kept; Z report jsonb), `psp_webhook_events` (pk event id), `audit_log`, `outbox_messages`, `processed_messages`.

## Projects

| Project | Role |
|---|---|
| `CoffeeShop.Payments` | implementation; everything `internal` except `PaymentsModule` |
| `CoffeeShop.Payments.Contracts` | `Events/PaymentEvents.cs`: `PaymentSucceeded`, `PaymentFailed`, `RefundIssued`, `ReceiptIssued` on `payments.payment-events.v1` |
| `CoffeeShop.Payments.Tests` | unit: `ProviderTests` (cents, Stripe signatures and mapping, business date), `SchemaTests`; `CashRoundingTests` (every cents value); Integration (Docker): `CardPaymentTests` (with the success and failure metrics) and `CashPaymentTests` (rounding, change and tip, overtip, drawer lifecycle, expected and variance, no PSP, paper slips) and `RefundTests` (full card refund and webhook, cash line refunds and the cap, who may refund, a declined (and the failed-refund metric) and an unreachable PSP, automatic refunds); unit `RefundCalculatorTests` (T18 worked example); unit `ReceiptBuilderTests` (document snapshot, tax label, PDF) and Integration `ReceiptTests` (numbering without gaps under 20 parallel sales, print and email without keeping the address, card and refund receipts, PDF worker, Azurite blob store); unit `ZReportBuilderTests` (golden Z report of a hand-calculated day, PSP matching, business day across a clock change, CSV quoting, PDF) and Integration `DayCloseTests` (a seeded day against hand-calculated figures and the tips CSV, close and reopen rules, a running card payment and PSP differences with the mismatch metric); unit `SalesTaxReportBuilderTests` (totals equal the Z reports on random days, golden CSV, monthly-filing warning, NY quarters, PDF) and Integration `SalesTaxTests` (seeded Z reports: only the version in force and this store, JSON/CSV/PDF, owner sign-off); all on `PaymentsApp` (host with only Payments, Postgres container, fake Entra, fake PSP whose webhooks reach the host in memory, log capture) |

## Key files

| Path | Role |
|---|---|
| `PaymentsModule.cs` | registration, provider choice, consumer, endpoints |
| `PaymentsOptions.cs` | section `Payments`: `CardTimeout` (90 s), `MonitorInterval` (30 s), `PaperSlipWindow` (72 h), `RefundOwnerAfter` (90 days), `RefundOwnerAbove` (100.00), `TaxLabel` ("NY sales tax"), `ReceiptPdfInterval` (10 s), `SalesTaxMonthlyThreshold` (300,000); sections `Storage` (`BlobEndpoint` or `ReceiptsPath`) and `Email` (`Endpoint`, `Sender`) |
| `PaymentsMetrics.cs` | meter `CoffeeShop.Payments` (see Metrics) |
| `Persistence/PaymentsDbContext.cs` | tables and indexes; migrations in `Persistence/Migrations` |
| `Providers/` | [[src/Modules/Payments/CoffeeShop.Payments/Providers/README\|Providers]]: `IPaymentProvider`, Stripe, fake, `PspOptions`, `Cents` |
| `Features/CardPayments/` | [[src/Modules/Payments/CoffeeShop.Payments/Features/CardPayments/README\|CardPayments]]: payment model, endpoints, webhook, settlement, monitor |
| `Features/Orders/` | [[src/Modules/Payments/CoffeeShop.Payments/Features/Orders/README\|Orders]]: order snapshots and Ordering's events |
| `Features/Stores/` | [[src/Modules/Payments/CoffeeShop.Payments/Features/Stores/README\|Stores]]: store replica |
| `Features/Terminals/` | [[src/Modules/Payments/CoffeeShop.Payments/Features/Terminals/README\|Terminals]]: reader registry |
| `Features/CashPayments/` | [[src/Modules/Payments/CoffeeShop.Payments/Features/CashPayments/README\|CashPayments]]: cash endpoint and rounding |
| `Features/Drawers/` | [[src/Modules/Payments/CoffeeShop.Payments/Features/Drawers/README\|Drawers]]: drawer sessions and cash movements |
| `Features/Refunds/` | [[src/Modules/Payments/CoffeeShop.Payments/Features/Refunds/README\|Refunds]]: refund model, amounts and tax, endpoints, automatic refunds |
| `Features/DayClose/` | [[src/Modules/Payments/CoffeeShop.Payments/Features/DayClose/README\|Day close]]: X and Z reports, PSP reconciliation, tips export |
| `Features/SalesTax/` | [[src/Modules/Payments/CoffeeShop.Payments/Features/SalesTax/README\|Sales tax report]]: quarterly figures from the Z reports, CSV, PDF, sign-off |
| `Features/Receipts/` | [[src/Modules/Payments/CoffeeShop.Payments/Features/Receipts/README\|Receipts]]: numbering, document, PDF, blob storage, email |

## Wiring

| | |
|---|---|
| Provides queries | none |
| Requires queries | `ICatalogQueries` (optional: cashier first name on receipts, staff names in the Z report) |
| Consumes | `OrderCreated`, `OrderCancelled` (`ordering.order-events.v1`), `StoreSettingsChanged` (`catalog.menu-events.v1`) |
| Publishes | `PaymentSucceeded`, `PaymentFailed`, `RefundIssued`, `ReceiptIssued` |

References [[src/BuildingBlocks/CoffeeShop.Modularity/README|Modularity]], [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]], [[src/BuildingBlocks/CoffeeShop.Persistence/README|Persistence]], [[src/BuildingBlocks/CoffeeShop.Security/README|Security]], Ordering and Catalog `.Contracts`. Related: [[src/Modules/Ordering/README|Ordering]], the POS card flow in [[src/Web/CoffeeShop.Pos/README|Pos]]. Module rules: [[src/Modules/README|Modules]].

Test: `dotnet test --project src/Modules/Payments/CoffeeShop.Payments.Tests` (Integration tests need Docker)
