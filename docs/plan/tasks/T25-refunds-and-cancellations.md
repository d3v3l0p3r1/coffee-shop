# T25 · Refunds and paid-order cancellations

**Phase:** 3 · **Estimate:** M

## Goal
Managers can refund a whole order or some lines, by card (back to the card through the PSP) or cash (from the drawer); cancelling a paid order refunds it automatically; tax refunded is tracked for the tax report.

## Plan refs
§6 Payments row (refunds, `RefundIssued`), §4.3 failure handling, §10.1 (tax records), §10 (audit).

## Depends on
T23, T24, T14 (manager override), T18 (`OrderCancelled{WasPaid}`).

## Scope
**In:** refund model and API, PSP refund, cash refund, automatic refund on paid cancellation, tax-refund computation, `RefundIssued`, POS refund screen.
**Out:** loyalty point reversal (T36 consumes `RefundIssued`).

## Design

### Data model
```
refunds (id uuid pk -- client generated, store_id, order_id, payment_id, method, status text -- Pending | Succeeded | Failed,
  amount numeric(12,2), tax_refunded numeric(12,2), tip_refunded numeric(12,2),
  lines jsonb null -- [{lineId, quantity}], reason text, psp_refund_id null,
  issued_by_staff_id, approved_by_staff_id, drawer_session_id null, created_at, completed_at)
```

### Amount rules
- **Full refund:** amount = amount collected (cash: the rounded amount actually paid); tax refunded = order tax total; tip refunded only if the manager ticks "refund tip" (default no).
- **Line refund:** for each refunded line, `refundLine = lineTotal × qty/lineQty` (to the cent); `tax_refunded` = round half-up of (Σ refunded **taxable** line amounts × order tax rate); amount = Σ refundLine + tax_refunded. Total refunds for an order can never exceed amount collected + tip.
- Card refund goes to the original payment (`IPaymentProvider.RefundAsync`, idempotency key = refund id). Cash refund creates a `Refund` cash movement (negative) and needs an open drawer.
- Refunds older than 90 days or above $100 need Owner role **(design choice, configurable)**.

### API (`/api/payments/...`)
| Method | Path | Role |
|---|---|---|
| POST | `/refunds` `{ refundId, orderId, lines?, refundTip, reason, method? }` | Manager or Cashier + manager override |
| GET | `/refunds?orderId=` | Cashier |

Method defaults to the original payment method; cash refund of a card payment only with Owner role.

### Automatic refund
On `OrderCancelled{WasPaid=true}` (including `PaymentAfterCancel`): create a full refund (system actor), card via PSP; for cash, create a `Pending` cash refund shown on the POS to be completed by a manager from the drawer.

### Events
`RefundIssued` when a refund reaches `Succeeded`. PSP refund webhooks (`charge.refunded` / `refund.updated`, verify names) update status; failure → `Failed`, alert in T31.

## Acceptance criteria
1. Full card refund in Stripe test mode returns money to the test card and publishes one `RefundIssued` with correct `TaxRefunded`.
2. Partial line refund on a mixed taxable/exempt order computes tax refunded only on taxable lines (unit-tested with the T18 worked example).
3. Sum of refunds cannot exceed the amount paid (409).
4. Paid order cancelled from POS triggers an automatic full refund.
5. Every refund records issuer and approver; appears in audit log.

## Tests
Unit: refund amount and tax math. Integration: card refund via Fake provider + webhook, cash refund with drawer, automatic refund handler idempotency.
