# T18 · Ordering module (order lifecycle, pricing, NY sales tax)

**Phase:** 2 · **Estimate:** L

## Goal
Ordering owns the order: it prices orders from its own copy of the menu, computes NY sales tax per line, runs the order state machine from events, and pushes live status to POS screens.

## Plan refs
§4.3 counter flow and failure handling, §5 (choreography, Ordering owns order state, local menu copy, SignalR), §6 Ordering row, §10.1 (tax rules, combos, tips not taxed, no service charges, rounding), §8.4.

## Depends on
T06, T07, T09, T14, T15, T16, T17.

## Scope
**In:** menu and store replicas; quote and create order; tax engine; discounts; state machine; cancel and timeout; order queries; order number; SignalR hub; data retention.
**Out:** payments (T23–T25); offline sync specifics (T30); online channel and loyalty redemption (T37/T36, add then).

## Design

### Replicas (from `catalog.menu-events.v1`, bootstrapped from `catalog.menu-snapshot.v1`)
```
menu_item_replicas (store_id, menu_item_id, version, payload jsonb, is_available, is_deleted, pk(store_id,menu_item_id))
store_replicas     (store_id, version, payload jsonb)
```
Apply an event only if `event.version > stored.version` (idempotent and order-safe). On first start with an empty replica, read the compacted snapshot topic from the beginning before accepting orders (readiness `/health` reports unhealthy until done).

### Order model
```
orders (id uuid pk  -- client-generated UUIDv7,
  store_id, order_number int, business_date date, channel, consumption_mode,
  status text,  -- Pending | Paid | InProgress | Completed | Cancelled
  customer_id uuid null, ticket_label varchar(20) null,
  subtotal, discount_total, taxable_subtotal, exempt_subtotal numeric(12,2),
  tax_rate numeric(7,5), tax_total, total numeric(12,2), currency char(3),
  created_by_staff_id uuid null, created_at, paid_at, in_progress_at, completed_at, cancelled_at,
  cancel_reason text null, price_source text default 'Server')   -- 'OfflineClient' see T30
order_lines (id uuid pk, order_id, menu_item_id, name, size_code, quantity int,
  unit_price, modifiers jsonb, line_discount, line_total numeric(12,2),
  tax_category, taxable bool, combo_id uuid null, station, notes varchar(100) null)
order_number_counters (store_id, business_date, last_number, pk(store_id, business_date))
```
Order number: per store per business day (`business_day_starts_at`, store time zone), 1–999 then wraps; shown on KDS and receipt.

### Pricing and tax algorithm (pure domain service `OrderCalculator`, 100% unit-tested)
1. For each requested line: load replica item; reject if missing, deleted or unavailable (409 with `unavailableItems[]`); size must exist; modifier selections must satisfy each group's min/max and options must be available.
2. `unitPrice` = size price; `modifierTotal` = Σ(option.priceDelta × option quantity); `lineGross` = (unitPrice + modifierTotal) × quantity.
3. Discounts (Manager role or override, T14): line discount (amount or %) then order discount allocated to lines pro-rata by `lineGross`, rounding each allocation to the cent with the remainder on the largest line. `lineTotal` = lineGross − discounts, never < 0.
4. **Taxable flag per line** = `store_tax_rules[taxCategory, consumptionMode]`. For a **combo** line: taxable if *any* component would be taxable (§10.1 bundle rule) — the whole combo price is taxable.
5. `taxableSubtotal` = Σ lineTotal of taxable lines; `exemptSubtotal` = Σ of the rest.
6. `taxRate` = store rate with the latest `effectiveFrom ≤ business_date`.
7. `taxTotal` = round **half-up** (`MidpointRounding.AwayFromZero`) of `taxableSubtotal × taxRate` to 2 decimals (method to be confirmed by accountant; keep it in one function).
8. `total` = `taxableSubtotal + exemptSubtotal + taxTotal`. Tips and cash rounding are **not** part of the order (Payments, T23/T24). No service charge lines exist.

Worked example (rate 8.875%): to-go latte M $5.25 + oat milk $0.75 = $6.00 (PreparedFoodAndDrink, taxable); to-go dozen bagels $14.00 (PackagedGroceryFood, exempt). taxable $6.00 → tax $0.5325 → **$0.53**; total **$20.53**. Same order dine-in: taxable $20.00 → tax $1.775 → **$1.78**; total **$21.78**. These two cases are required unit tests.

### API (`/api/ordering/...`)
| Method | Path | Role | Notes |
|---|---|---|---|
| POST | `/orders/quote` | Cashier | same body as create; returns priced lines and totals; stores nothing |
| POST | `/orders` | Cashier | body `{ orderId, consumptionMode, ticketLabel?, customerId?, lines:[{ lineId, menuItemId, sizeCode, quantity, modifiers:[{optionId, quantity}], notes?, discount? }], orderDiscount? }`. Client prices are ignored. Idempotent on `orderId`: same body → 200 with existing order; different body → 409. Creates `Pending`, publishes `OrderCreated`. |
| GET | `/orders/{id}` | Cashier, Barista | |
| GET | `/orders?businessDate=&status=&number=&cursor=` | Cashier | today by default |
| POST | `/orders` with `recordedAt` | Manager | paper-slip entry after an outage (T24): priced with menu/tax valid at `recordedAt` (≤ 72 h ago), `business_date` from it, `price_source = PaperSlip` |
| POST | `/orders/{id}/cancel` | Cashier if `Pending`; Manager (or override) if `Paid`/`InProgress` | body `{ reason }` → `Cancelled`, publishes `OrderCancelled{WasPaid}`. `Completed` orders are not cancelled; use refund (T25). |

### State machine (event-driven)
| Current | Trigger | Next | Publishes |
|---|---|---|---|
| — | `POST /orders` | Pending | `OrderCreated` |
| Pending | `PaymentSucceeded` (sum of succeeded payments ≥ total − allowed cash rounding) | Paid | `OrderPlaced` |
| Pending (paper-slip order with `recordedAt`) | `PaymentSucceeded` | Completed | `OrderCompleted` only (no KDS ticket) |
| Pending | `PaymentFailed` | Pending (POS may retry or switch to cash) **(design choice: §4.3 says Cancelled; retry is allowed because nothing reaches the KDS either way)** | — |
| Pending | cancel, or no payment for 15 min (background job, configurable) | Cancelled | `OrderCancelled{WasPaid=false}` |
| Paid | `OrderInProgress` | InProgress | — |
| Paid / InProgress | `OrderReady` | Completed | `OrderCompleted` |
| Paid / InProgress | Manager cancel | Cancelled | `OrderCancelled{WasPaid=true}` → Payments refunds (T25) |
| Cancelled | `PaymentSucceeded` (race with timeout) | Cancelled | `OrderCancelled{WasPaid=true, Reason=PaymentAfterCancel}` |
| Completed / Cancelled | any other event | unchanged | — (log + metric) |

Events across topics may arrive out of order (e.g. `OrderReady` before `OrderInProgress`); the table handles that. Use `xmin` concurrency; on conflict retry the handler.

### Real-time status
SignalR hub `/hubs/orders` (mapped by the host): group `store:{storeId}`; message `OrderStatusChanged { orderId, orderNumber, status, at }`. Phase 2 adds group `order:{orderId}` for customers. The host runs a single replica in MVP (no backplane, T40 adds one).

### Retention
`ticket_label` nulled after 2 days. Orders and lines kept 7 years (no purge job; partitioning by year is a later optimisation).

## Acceptance criteria
1. Quote and create return identical totals for the same body; both worked examples above produce exactly those amounts.
2. An unavailable item or invalid modifier selection returns 409/400 with details; nothing is stored.
3. Creating the same `orderId` twice returns the same order and one `OrderCreated` event.
4. A tax rate added with a future `effectiveFrom` is used only from that business date (fake clock test).
5. Each state transition in the table is covered by a test, including out-of-order and duplicate events.
6. POS receives `OrderStatusChanged` within 1 s of the state change.
7. Pending orders older than 15 min are cancelled automatically.

## Tests
Unit: `OrderCalculator` (tax matrix, combos, discounts, rounding, worked examples), state machine. Integration: API, replica bootstrap from snapshot, handlers incl. idempotency, SignalR test client.
