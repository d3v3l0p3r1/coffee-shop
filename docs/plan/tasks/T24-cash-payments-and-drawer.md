# T24 · Cash payments, cash rounding and cash drawer

**Phase:** 3 · **Estimate:** M

## Goal
Cash is a first-class payment method (NYC and NY State law): the POS takes cash with customer-favourable nickel rounding, records change and cash tips, and tracks the cash drawer from opening float to count.

## Plan refs
§10.1 "Cash must be accepted" (cash law, max bill, no higher price for cash, round down to the nickel, record rounding per order), §4.3 (cash never depends on internet), ADR-014, D15.

## Depends on
T23 (Payments module, snapshots). Offline cash is completed in T30.

## Scope
**In:** cash payment endpoint, rounding rule, change and cash tip, drawer sessions, paid-in/paid-out, events, POS cash screens.
**Out:** day close report (T27); offline queue (T30).

## Design

### Rounding rule
`roundedDue = floor(total / increment) × increment` with `increment` from store settings (`0.05`). `roundingAdjustment = total − roundedDue` (0.00–0.04, never negative). The customer pays **less or equal**, never more. Example: total $20.53 → cash due **$20.50**, adjustment $0.03. Card payments are not rounded.

### Data model additions
```
drawer_sessions (id pk, store_id, device_id, opened_at, opened_by_staff_id, opening_float,
  closed_at null, closed_by_staff_id null, counted_amount null, expected_amount null, variance null, notes)
cash_movements (id pk, store_id, drawer_session_id, type text -- Sale | Refund | PaidIn | PaidOut | TipOut,
  amount numeric(12,2) -- signed, into drawer positive, order_id null, payment_id null,
  staff_id, reason null, at)
```

### API (`/api/payments/...`)
| Method | Path | Role | Notes |
|---|---|---|---|
| POST | `/drawer-sessions` | Cashier | open drawer for this device `{ id, openingFloat }`; one open session per device |
| GET | `/drawer-sessions/current` | Cashier | running expected cash |
| POST | `/drawer-sessions/{id}/movements` | Manager (or override) | `PaidIn` / `PaidOut` with reason |
| POST | `/drawer-sessions/{id}/close` | Manager | `{ countedAmount, notes }` → computes expected and variance (feeds T27) |
| POST | `/cash-payments` | Cashier | `{ paymentId, orderId, amountTendered, tipAmount = 0 }` |

`/cash-payments` rules: order snapshot Open (same 409 `order-not-ready` retry as T23); open drawer session required (409 `drawer-closed`); `amountTendered ≥ roundedDue`; `0 ≤ tipAmount ≤ amountTendered − roundedDue`; `changeGiven = amountTendered − roundedDue − tipAmount`. Writes payment `Succeeded` with `amount_due=total`, `amount_collected=roundedDue`, `rounding_adjustment`, `cash_tendered`, `change_given`, `tip_amount`; cash movement `Sale` = roundedDue + tip; publishes `PaymentSucceeded{Method=Cash}`. Idempotent on `paymentId`.

Ordering accepts the payment as full when `AmountCollected + RoundingAdjustment ≥ Total` (T18).

### POS cash screen (in T20 app)
Amount due (rounded) with the rounding shown ("Cash rounding −$0.03"); quick tender $5/$10/$20/exact; bills larger than `cash_max_bill` show a warning (staff may refuse); change due in large font; optional "keep the change as tip".

### Rules from law (must hold)
- No price difference for cash beyond customer-favourable rounding; no fee lines.
- Cash works even if Stripe or our card flow is down; cash endpoint does not call any external system.

### Manual cash sale entry after an outage (MVP fallback for internet loss)
When the POS cannot reach the cloud, staff sell for cash on paper (numbered slips, printed price list with tax table; runbook in T31). Afterwards a Manager enters each slip:
- POS screen "Enter paper sales" (Manager role): pick items as usual, set consumption mode, set the **original time** from the slip, cash tendered.
- `POST /api/ordering/orders` with `recordedAt` (Manager only; must be within the last 72 h) → order priced with the menu and tax rate valid at `recordedAt`, `business_date` from `recordedAt`, `price_source = PaperSlip`, slip number stored in `ticket_label`. When the cash payment arrives, Ordering moves the order **Pending → Completed** and publishes only `OrderCompleted` (no `OrderPlaced`, so no KDS ticket; T18).
- `POST /api/payments/cash-payments` with the same `recordedAt` and the drawer session of that day (re-opened by the Manager if the day was closed; the Z report is then re-issued as a new version, T27).
- If a paper slip total differs from the computed total, the slip amount wins (customer already paid) and the difference is recorded as a manager adjustment.

## Acceptance criteria
1. Totals ending in 0–4 / 5–9 cents round down to 0 / 5 cents; adjustment recorded per payment; never rounds up (property-based test over all cents values).
2. Change and tip arithmetic validated; overtip rejected (400).
3. Cash payment without an open drawer returns 409; opening a second drawer on the same device returns 409.
4. Expected cash = opening float + Σ cash movements; variance = counted − expected.
5. Cash payment completes in < 500 ms server time and does not depend on PSP availability (test with PSP adapter returning errors).
6. Ten paper slips from an outage can be entered in under 10 minutes; they land on their original business date, appear in the Z report and tax report, and never show on the KDS.

## Tests
Unit: rounding (property-based with FsCheck or a loop over 0.00–0.99), change/tip. Integration: endpoints, drawer lifecycle, events, idempotency.
