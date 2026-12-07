# T30 · Offline-capable POS (queue, sync, offline cash)

**Phase:** 6 (phase 2 features; moved out of MVP on 7 Dec 2026) · **Estimate:** L

> At launch the shop uses a 4G/5G backup router and the paper cash fallback with later entry (T24, T31 runbook). This task replaces the paper step with an offline-capable POS.

## Goal
When the shop's internet, Azure or the PSP is down, the counter keeps selling: menu stays available, cash orders are taken and printed locally, orders are queued in the tablet and sync automatically and exactly once when the connection returns.

## Plan refs
§4.3 offline counter (IndexedDB, UUIDv7 idempotency key, PSP offline mode), §10.1 (cash legally required, must not depend on internet), A6, R2b, R3, ADR-010, §9.2 (4G backup router).

## Depends on
T20, T23, T24, T26, T18; T23 open point on PSP offline mode.

## Scope
**In:** service worker caching, IndexedDB stores, connectivity detection, offline order + cash flow, local receipt printing, sync engine, server support for offline orders, conflict handling, UI states.
**Out:** offline KDS (KDS shows "offline"; staff use printed tickets / verbal fallback, documented in the runbook).

## Design

### Client storage (IndexedDB via a small JS interop module)
| Store | Content |
|---|---|
| `bootstrap` | last `GET /bff/pos/bootstrap` (menu, store settings incl. tax rules and rates, roster) + ETag |
| `outbox` | queued commands `{ seq, type: CreateOrder | CashPayment | Cancel, body, createdAt, attempts, lastError }` |
| `orders` | local copy of orders created on this device today (for the orders list while offline) |
| `drawer` | current drawer session id and running expected cash |

Staff PIN offline: roster includes a **device-local PIN verifier** (salted PBKDF2 hash per staff) **(design choice)** so PIN switch works offline; staff token is not available offline, so actions are recorded with `staffId` and validated by the server on sync using the device token + `X-Offline-Staff-Id` (accepted only for synced offline commands, audited).

### Offline detection
Online = last call to `/alive` of the host succeeded within 10 s **and** SignalR connected. Banner shows "Offline – N orders waiting to sync".

### Offline order flow
1. Same UI. Totals are computed **on the client** with a shared C# `OrderCalculator` (the T18 domain library compiled into the WASM app; one code base, so results match the server). Uses the cached tax rules/rate.
2. Payment: **Cash** always available. **Card** only if the PSP terminal supports offline/store-and-forward for our integration (T23 open point); otherwise the Card button is disabled with "Card unavailable offline — cash only" (allowed by law: cash must be accepted, card is optional).
3. Order number offline: prefix `O-` + device sequence (e.g. `O-07`) to avoid clashes; the server keeps it as `ticket_label` suffix and assigns a normal number on sync.
4. Receipt printed locally from the client receipt document (marked "Offline – receipt no. assigned on sync"); the official receipt record is created on sync (T26).
5. Barista gets a printed ticket or the cashier calls the order (runbook).

### Sync engine
- Runs when online; processes `outbox` strictly in `seq` order; each command carries its client id (`orderId`, `paymentId`) so the server is idempotent (T18, T24).
- `POST /api/ordering/orders` with `{ ..., offline: { createdAt, menuVersion, clientTotals } }`: server re-prices; if server total ≠ client total **and** the difference comes from a menu/price change after `createdAt`, the server **keeps the client prices** (`price_source = OfflineClient`), because the customer already paid. Any other mismatch is accepted with the client totals and flagged for manager review (metric + admin list). Orders older than the business day are attached to their original `business_date`.
- Then `POST /api/payments/cash-payments` with original `createdAt`; drawer session from the device.
- Exponential backoff (1 s → 60 s); permanent 4xx errors move the command to a "needs attention" list visible to the manager, never silently dropped.
- Synced paid orders flow normally (KDS will receive them; KDS hides tickets with `offline.createdAt` older than 15 min and marks them "already served").

## Acceptance criteria
1. With network disabled on the tablet (dev tools / airplane mode), a cashier can take 20 cash orders, print receipts, and switch staff by PIN.
2. On reconnect all 20 orders and payments appear exactly once on the server in the right business day; Z report includes them.
3. Killing the browser mid-sync and restarting does not duplicate anything.
4. A price change made while the tablet was offline does not change what the customer paid; the order is marked `OfflineClient`.
5. If the PSP has no offline mode for our integration, card is disabled offline and cash stays available.
6. Playwright test with network emulation covers 1–3.

## Tests
Playwright offline scenarios; unit tests for the sync engine ordering and backoff; integration tests for the server's offline order acceptance rules.

## Open points
- PSP offline mode (Stripe Terminal) — verify support, limits (amount per transaction, total offline volume) and liability.
