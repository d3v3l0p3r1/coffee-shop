# T23 · Payments module core and card payments through the PSP (Stripe Terminal)

**Phase:** 3 Payments & receipts (weeks 10–12) · **Estimate:** L

## Goal
The cashier starts a card payment from the POS, the customer taps the card and picks a tip on the PSP terminal, the PSP confirms through a signed webhook, and Payments publishes `PaymentSucceeded` or `PaymentFailed`. Card data never touches our systems.

## Plan refs
§4.3 steps 2–4, §6 Payments row, §10 (PCI DSS: terminals, webhook signatures, idempotency keys), §10.1 (PSP requirements, tips on terminal, no surcharge), §7.2, D10, R7.

## Depends on
T02 B4 (PSP test account and keys), T06, T07, T09, T14, T15, T17 (store replica), T18 (`OrderCreated`).

## Scope
**In:** order snapshots from events; payment model; `IPaymentProvider` abstraction with Stripe and Fake implementations; terminal registry; start/cancel card payment; webhook endpoint; tips on terminal; events; Key Vault for PSP keys.
**Out:** cash (T24); refunds (T25); receipts (T26); day close (T27); online card payments (T37).

## Design

### Data model (`payments` schema)
```
order_snapshots (order_id pk, store_id, order_number, business_date, channel, consumption_mode,
  customer_id null, lines jsonb, subtotal, discount_total, taxable_subtotal, exempt_subtotal,
  tax_rate, tax_total, total, currency, status text -- Open | Paid | Cancelled,
  created_at, updated_at)
terminals (id pk, store_id, psp_reader_id, label, paired_device_id null, is_active)
payments (id uuid pk -- client generated, store_id, order_id, method text -- Card | Cash,
  status text -- Initiated | Processing | Succeeded | Failed | Cancelled,
  amount_due, amount_collected, rounding_adjustment, tip_amount numeric(12,2), currency,
  psp_reference null, psp_reader_id null, card_brand null, card_last4 char(4) null,
  cash_tendered null, change_given null, drawer_session_id null,
  staff_id null, failure_reason null, created_at, completed_at)
psp_webhook_events (event_id pk, type, received_at, payload jsonb, processed_at null)
```
Retention 7 years (no purge).

### Consumed events
| Event | Handling |
|---|---|
| `OrderCreated` | upsert `order_snapshots` (status Open) |
| `OrderCancelled` | snapshot → Cancelled; any `Processing` card payment is cancelled at the reader; if `WasPaid`, start automatic refund (T25) |
| `StoreSettingsChanged` | store replica (cash rules, certificate, receipt footer, time zone) |

### Provider abstraction
```csharp
public interface IPaymentProvider
{
    Task<StartResult> StartTerminalPaymentAsync(StartTerminalPayment cmd, CancellationToken ct); // amount, currency, readerId, idempotencyKey=paymentId, tipping on
    Task CancelTerminalActionAsync(string readerId, CancellationToken ct);
    Task<RefundResult> RefundAsync(RefundCommand cmd, CancellationToken ct);                     // T25
    WebhookParseResult ParseAndVerifyWebhook(string body, IHeaderDictionary headers);            // signature check
}
```
- **StripeTerminalProvider** (`Stripe.net`): server-driven integration — create a `PaymentIntent` (`payment_method_types=[card_present]`, amount in cents, `metadata.orderId/paymentId/storeId`, idempotency key = `paymentId`) and ask the reader to process it with **on-reader tipping** enabled; final amount includes the tip (`amount_details.tip`). Verify exact API names against current Stripe docs at implementation time.
- **FakePaymentProvider** for local runs, the Azure environment before go-live, and tests: simulates tap after 2 s, configurable decline/timeout via magic amounts (e.g. total ending in `.13` = decline, `.14` = timeout) and calls our webhook endpoint with a fake signed payload. Used by Aspire, E2E tests and the POS before the PSP account exists (R7).
- Keys: `Psp:Stripe:ApiKey` and `Psp:Stripe:WebhookSecret` from Key Vault (host managed identity; only the Payments module reads these settings); never in config files.

### API (`/api/payments/...`)
| Method | Path | Role | Notes |
|---|---|---|---|
| GET | `/terminals` | Cashier | readers of the store; POS picks its paired reader |
| POST | `/terminal-payments` | Cashier | `{ paymentId, orderId, terminalId }`. 409 `order-not-ready` with `Retry-After: 1` if the snapshot is not there yet (event lag); 409 if order not Open or already has a Succeeded payment. Creates payment `Processing`, starts reader → 202 `{ paymentId, status }`. Idempotent on `paymentId`. |
| POST | `/terminal-payments/{id}/cancel` | Cashier | cancels reader action → `Cancelled`, publishes `PaymentFailed{Reason=CancelledAtTerminal, Retryable=true}` |
| GET | `/payments/{id}`, `/payments?orderId=` | Cashier | status, failure reason |
| POST | `/webhooks/psp/stripe` (mapped by the host at `/webhooks/psp/stripe`) | anonymous | verify signature (reject 400 if invalid), store in `psp_webhook_events` (dedupe by event id), process in the same transaction, return 200 quickly |
| POST | `/dev/simulate-success` | Cashier, **Development only** | the stub from T20 |

### Webhook processing
| PSP event (Stripe names, verify) | Effect |
|---|---|
| `payment_intent.succeeded` / reader action succeeded | payment → `Succeeded`; `amount_collected` = intent amount − tip; `tip_amount`; card brand/last4 from the charge; snapshot → Paid; publish `PaymentSucceeded` |
| `payment_intent.payment_failed` / reader action failed | payment → `Failed` with reason (`Declined`, `Error`); publish `PaymentFailed` |
| no result after 90 s | background check queries the PSP; if still pending, cancel the reader action → `Failed{Timeout}` |

The PSP is the source of truth: if a webhook is lost, a reconciliation job every 5 min queries PSP for `Processing` payments older than 2 min.

### Tips
Tip is chosen on the terminal (suggested 15/18/20% + custom + no tip, configured in the PSP dashboard or per request). Tip is stored separately, never taxed, and reported per staff (T27). No tip deduction logic (§10.1).

### PCI
Only PSP references, brand and last 4 digits are stored. No PAN, no track data, no CVV. POS never talks card data. Document target SAQ type with the PSP (likely SAQ P2PE or B-IP / C-VT depending on device — PSP to confirm).

## Acceptance criteria
1. With the Fake provider: tap → order becomes Paid and appears on KDS; decline and timeout produce `PaymentFailed` with the right reason and the order stays Pending (POS can retry or pay cash).
2. With Stripe test mode and a real/simulated reader: same as 1, including a tip chosen on the reader, which appears in `PaymentSucceeded.TipAmount`.
3. Replaying the same webhook 3 times produces one state change and one event; a webhook with a bad signature is rejected with 400 and logged.
4. Starting a payment twice with the same `paymentId` makes one PaymentIntent (idempotency key).
5. Lost webhook: reconciliation job settles the payment within 5 min.
6. Starting a payment for an order whose `OrderCreated` is not yet consumed returns 409 + `Retry-After`; POS retries and succeeds.
7. No card data other than brand/last4 in DB or logs (test with log capture).

## Tests
Unit: state transitions, amount conversions (decimal ↔ cents). Integration: Fake provider full flow, webhook signature (Stripe test helper), idempotency, reconciliation job. Contract tests for the Stripe adapter against Stripe test mode run nightly (not on every PR).

## Open points
- PSP terminal offline / store-and-forward support for server-driven readers: **verify with Stripe** (affects T30).
