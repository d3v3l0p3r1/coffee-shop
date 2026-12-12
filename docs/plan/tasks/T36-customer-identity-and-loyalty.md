# T36 · Customer identity and Loyalty module

**Phase:** 6 Phase 2 (+6–10 weeks) · **Estimate:** L

> Phase 2 spec: refine the open points at the start of phase 2, but the design below is implementable as is.

## Goal
Customers can create an account (or be identified at the counter), earn points on completed orders, redeem rewards, and control their personal data. Loyalty is the **only** module that stores customer personal data.

## Plan refs
§4.2 (loyalty points and rewards, phase 2), §6 Loyalty & Customers row, §10 (Entra External ID, consent, export/deletion, events carry customerId only, NY SHIELD, no biometrics), §8.4 (hard deletion), A10.

## Depends on
MVP done; T07 (loyalty events), T18, T25 (`RefundIssued`), T14 patterns.

## Scope
**In:** Entra External ID tenant and user flows; customer profile; consent; points ledger; earning and reversal rules; rewards and redemption; counter lookup; data export and deletion; events; guest contact records for notifications.
**Out:** customer web UI (T37); notification sending (T38).

## Design

### Identity
Entra External ID (customer tenant): sign-up/sign-in with email OTP, Google, Apple. App `coffeeshop-customer` (SPA). Token claim `oid` = `customerId` link via profile table. Role `Customer`. The host accepts both issuers (staff tenant and customer tenant) with separate schemes.

### Data model (`loyalty` schema)
```
customers (id uuid pk -- customerId, external_oid uuid unique null, store_id (home store), first_name, email, phone null,
  marketing_consent bool, consent_at, terms_version, status text -- Active | Erased, created_at, last_activity_at)
points_ledger (id pk, store_id, customer_id, order_id null, delta int, reason text -- Earn | Reverse | Redeem | Adjust | Expire, at)
balances (customer_id pk, points int, updated_at)
rewards (id pk, store_id, name, points_cost int, discount_type text -- FreeItem | Amount, discount_value numeric(12,2) null, menu_item_id null, is_active)
redemptions (id pk, customer_id, reward_id, status text -- Reserved | Confirmed | Released, order_id null, reserved_at, expires_at)
guest_contacts (id pk, order_id unique, email null, phone null, expires_at)   -- for online guest notifications, purged after 30 days
```

### Rules (configurable per store)
- Earn **1 point per $1** of `Total` (excluding tax? → **design choice: on net sales before tax**, from `OrderCompleted` lines Σ lineTotal), rounded down. Only orders with `CustomerId`.
- Reverse proportionally on `RefundIssued` (points = floor(refund amount before tax)) → `PointsReversed`.
- Redeem: `POST /rewards/{id}/redeem` → `Reserved` (15 min) → client passes `loyaltyRedemptionId` to `POST /orders` → Ordering validates through the **query interface** `ILoyaltyQueries.GetRedemptionAsync` (read-only, allowed) and applies the discount line → Loyalty confirms on `OrderPlaced` with that redemption (OrderCreated/OrderPlaced carry `LoyaltyRedemptionId`), releases on `OrderCancelled` or expiry → `RewardRedeemed` on confirm.

### API (`/api/loyalty/...`)
| Method | Path | Role |
|---|---|---|
| GET/PUT | `/me` (profile, consent) | Customer |
| GET | `/me/balance`, `/me/history` | Customer |
| GET | `/me/export` (JSON of all personal data) | Customer |
| DELETE | `/me` → hard delete PII, keep anonymised ledger rows (customer_id kept as random id, status `Erased`) | Customer |
| POST | `/customers/lookup` with `{ phone }` or `{ code }` (QR from the customer app); a body instead of `?phone=` keeps the number out of request logs | Cashier |
| POST | `/rewards/{id}/redeem` | Customer or Cashier (for a looked-up customer) |
| CRUD | `/admin/rewards` | Manager |
| — | `ILoyaltyQueries.GetRedemptionAsync(id)`, `ILoyaltyQueries.GetContactAsync(customerId or orderId)` in `CoffeeShop.Loyalty.Contracts` | in-process query interface for Ordering and Notifications (becomes an internal HTTP API with managed identity auth if Loyalty is extracted) |

### Events
Publishes `PointsEarned`, `PointsReversed`, `RewardRedeemed`. Consumes `OrderCompleted`, `RefundIssued`, `OrderPlaced`, `OrderCancelled`.

## Acceptance criteria
1. Customer signs up with email OTP; counter cashier attaches the customer by QR/phone; completing the order earns the right points once.
2. Refund reverses points proportionally.
3. Reward reserve → order → confirm works; abandoned reservation releases after 15 min.
4. Export returns all personal data; delete removes PII and the customer can no longer be looked up; ledger totals still add up.
5. No PII in any event, log or other module schema (scan test).

## Open points
- ~~Points rule (before or after tax), expiry policy, inactivity deletion period — owner decision.~~ Decided 2026-12-12: before tax, no expiry, 24 months (defaults in `LoyaltyOptions`, [[docs/decisions|decision log]] item 9).
- Built: see [[src/Modules/Loyalty/README|Loyalty]]. Not yet run against a real External ID tenant (Azure not deployed); Google and Apple sign-in need their developer console apps.
