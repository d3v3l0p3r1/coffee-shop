---
tags:
  - type/feature
  - module/ordering
  - status/final
  - phase/mvp
aliases:
  - Orders feature
---

# Ordering · Orders

The order lifecycle, pricing and NY sales tax (task [[docs/plan/tasks/T18-ordering-module|T18]]). Part of [[src/Modules/Ordering/README|Ordering]]; endpoints are listed there. Prices come from [[src/Modules/Ordering/CoffeeShop.Ordering/Features/Replicas/README|Replicas]].

## Data model (schema `ordering`)

| Table | Type | Notes |
|---|---|---|
| `orders` | `Order` | store-scoped aggregate (`xmin`); id from the POS (UUIDv7); `order_number` 1–999 per store and business day; `status` `Pending`, `Paid`, `InProgress`, `Completed`, `Cancelled`; totals `numeric(12,2)`, `tax_rate numeric(7,5)`; `cash_rounding_increment` copied from the store; `price_source` `Server` or `PaperSlip` with `recorded_at`; `request_hash` (SHA-256 of the create body) for idempotency; `approved_by_staff_id` for discounts and paper slips; `loyalty_redemption_id` (T36) |
| `order_lines` | `OrderLineRow` | pk `(order_id, id)`, `position`, `modifiers jsonb` (`OrderLineModifier[]`), `line_discount` (line + share of the order discount), `line_total`, `tax_category`, `taxable`, `combo_id`, `station`, `notes` |
| `order_payments` | `OrderPayment` | one row per `PaymentSucceeded` (pk `payment_id`, collected amount without tip) |
| `order_number_counters` | `OrderNumberCounter` | pk `(store_id, business_date)`; `INSERT … ON CONFLICT DO UPDATE SET last_number = last_number % 999 + 1 RETURNING` in the create transaction |

Retention: `ticket_label` is erased after 2 days by the sweeper; orders and lines are kept (7 years, no purge job).

## Pricing (`OrderCalculator`, pure)

1. Each line: the item must exist and be available, the size must exist (a single-size item may omit it), options must belong to the item's groups, respect each group's min/max and be available. Problems: 400 per field; sold out or gone: 409 `unavailableItems`.
2. `lineGross = (size price + Σ option delta × option quantity) × quantity`.
3. Line discount (amount or percent), then the order discount spread pro rata over what is left of each line, cents rounded, the remainder on the largest line; never below 0.
4. Taxable = the store rule for (tax category, consumption mode). A combo is taxable as a whole when any component is; its components follow as lines with price 0, the combo line's id as `combo_id` and a stable id (`ComponentLineId`, UUID v8).
5. Rate = latest `effectiveFrom ≤ business date` (store time zone, day starts at `business_day_starts_at`); `tax = round(taxable × rate, 2, half away from zero)` in `OrderCalculator.Tax`, the one place to change if the accountant decides otherwise.
6. `total = taxable + exempt + tax`. Tips and cash rounding belong to Payments.

### Loyalty rewards (T36, `LoyaltyRewards.cs`)

With `loyaltyRedemptionId`, `PrepareAsync` reads the redemption through `ILoyaltyQueries` (resolved optionally: without the Loyalty module, 400). It must be `Reserved` and unexpired (or already attached to this order), for the order's `customerId` (400 otherwise) and this store (409). A free-item reward becomes a line discount of one unit (`lineGross / quantity`) on the first line of that item without a discount (409 when the order has none); an amount reward becomes the order discount (400 when the body has one too). The order is then priced again, so tax and rounding stay in one place. No manager needed: Loyalty confirms the redemption on `OrderPlaced`; `OrderCreated` and `OrderPlaced` carry the id.

Worked example (8.875 %): to-go latte M + oat milk $6.00 and a dozen bagels $14.00 → tax $0.53, total $20.53; dine-in → tax $1.78, total $21.78.

## State machine

`Order.RecordPayment`, `Start`, `Complete` and `Cancel` return a `Transition`; `OrderEvents.For` publishes what it means.

| Current | Trigger | Next | Publishes |
|---|---|---|---|
| — | `POST /orders` | Pending | `OrderCreated` |
| Pending | `PaymentSucceeded`, payments ≥ total (cash: − rounding increment) | Paid | `OrderPlaced` |
| Pending, paper slip | `PaymentSucceeded` | Completed | `OrderCompleted` |
| Pending | cancel, or 15 min unpaid (sweeper) | Cancelled | `OrderCancelled{WasPaid=false}` |
| Paid | `OrderInProgress` | InProgress | — |
| Paid, InProgress | `OrderReady` | Completed | `OrderCompleted` |
| Paid, InProgress | cancel with manager | Cancelled | `OrderCancelled{WasPaid=true}` |
| Cancelled | `PaymentSucceeded` | Cancelled | `OrderCancelled{WasPaid=true, PaymentAfterCancel}` |
| anything else | any event | unchanged | — (logged) |

Handlers (`OrderStateHandlers`) run in the inbox transaction; a concurrent change fails on `xmin` and the consumer retries.

## Real-time status

`OrdersHub` (`/hubs/orders`, policy `DeviceOrManager`) puts each connection into `store:{storeId}` from its `store_id` claim. `OrderNotifications` collects status changes in the scope, and `MenuChanged` once per store when a replica handler really changed the menu or store copy (T22), and `OrderNotificationInterceptor` sends them after the commit (best effort; POS screens reload on reconnect). Enums travel as strings. One replica in the MVP, no backplane (T40).

## Files

| File | Role |
|---|---|
| `OrderModel.cs` | `Order`, `OrderLineRow`, `OrderPayment`, `OrderNumberCounter`, `OrderStatus`, `PriceSource`, `Transition` |
| `OrderCalculator.cs` | pricing and tax, `PricingInput` → `PricingResult` |
| `OrderContracts.cs` | request and response records |
| `OrderEndpoints.cs` | endpoints and `OrderDesk` (shared steps of quote and create: roles, replicas, pricing, number, idempotency) |
| `OrderEvents.cs` | contract events from an order |
| `LoyaltyRewards.cs` | checks a loyalty redemption and turns it into a discount (T36) |
| `OrderingMetrics.cs` | meter `CoffeeShop.Ordering`: `ordering.orders_created` after the create commits (T31) |
| `OrderStateHandlers.cs` | `PaymentSucceeded`, `OrderInProgress`, `OrderReady` |
| `PendingOrderSweeper.cs` | payment timeout and ticket label retention |
| `OrdersHub.cs` | hub, `OrderStatusChanged`, `MenuChanged`, notifications after commit |

Open points: a paper slip is priced with today's menu copy (prices as of `recordedAt` would need menu history) and the tax rate of its own business date.
