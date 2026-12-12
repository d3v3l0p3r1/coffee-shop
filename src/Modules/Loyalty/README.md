---
tags:
  - type/module
  - module/loyalty
  - status/final
  - phase/2
aliases:
  - Loyalty module
---

# Loyalty module

Schema `loyalty` · routes `/api/loyalty` · consumer group `loyalty` · switch `Modules:Loyalty:Enabled`

Customer profiles, points and rewards (task [[docs/plan/tasks/T36-customer-identity-and-loyalty|T36]]). Phase 2: **off by default** (`Modules:Loyalty:Enabled=false`; the AppHost switches it on locally, Bicep `enableLoyalty` in Azure). The **only** module that stores customer personal data; everything else, events included, carries the random `customerId` alone.

Owner decisions of 2026-12-12 (defaults, all in `LoyaltyOptions`): 1 point per whole dollar of net sales (line totals after discounts, before tax), rounded down; points never expire; personal data erased after 24 months without activity.

## API

| Method | Path | Policy | Purpose |
|---|---|---|---|
| GET | `/me` | Customer | own profile with points and the card code behind the QR |
| PUT | `/me` | Customer | create (must send `acceptedTermsVersion` = `Modules:Loyalty:TermsVersion`) or update: first name, email, phone (E.164, US numbers typed any common way), marketing consent, home store. 409 when the phone belongs to another profile |
| DELETE | `/me` | Customer | erase: personal data and the sign-in link go, open reservations are released; the random id and the anonymous ledger stay. 204 |
| GET | `/me/balance` | Customer | points and available points (balance minus reserved rewards) |
| GET | `/me/history?limit=` | Customer | ledger entries, newest first (≤ 200) |
| GET | `/me/export` | Customer | JSON of everything held about the customer: profile, ledger, redemptions |
| POST | `/customers/lookup` | Cashier | body `{ phone }` or `{ code }` (QR): customer id, first name, points. A body, not a query string, so the phone never reaches request logs |
| GET | `/rewards?storeId=` | CustomerOrCashier | active rewards: the caller's store for staff, `storeId` for customers |
| POST | `/rewards/{id}/redeem` | CustomerOrCashier | reserve for 15 minutes; a cashier sends `{ customerId }` of a looked-up customer, of their own store's reward. 201 with the redemption, 409 when points do not cover it |
| DELETE | `/redemptions/{id}` | CustomerOrCashier | give a reservation back before an order uses it; 409 once an order holds it |
| GET/POST | `/admin/rewards` | Manager | list (incl. inactive) / create: name, `pointsCost`, `FreeItem` + `menuItemId` or `Amount` + `discountValue` |
| PUT/DELETE | `/admin/rewards/{id}` | Manager | edit / delete (open redemptions keep the terms they were taken with); audited |

Customers sign in with Entra External ID: a separate scheme, role `Customer` only, no store ([[src/BuildingBlocks/CoffeeShop.Security/README|Security]], tenant setup in [[infra/entra/README|infra/entra]]).

## Points and rewards

- **Earning** (`OrderCompleted` with a customer): points of an order = ⌊(net sales − refunded before tax) × rate⌋. Each event moves the order's points toward that target, so a refund seen before the completion (different topics), several partial refunds or a repeat end in the same place. `PointsEarned` / `PointsReversed` (key customerId). A refund may push the balance below zero when the points were already spent.
- **Redemption:** `POST /rewards/{id}/redeem` → `Reserved` (15 min) → the order passes `loyaltyRedemptionId`; Ordering checks it through `ILoyaltyQueries` and applies it as a discount ([[src/Modules/Ordering/CoffeeShop.Ordering/Features/Orders/README|Orders]]). `OrderCreated` attaches the order (the hold then no longer expires), `OrderPlaced` confirms it (ledger `Redeem`, `RewardRedeemed`), `OrderCancelled` releases it and gives confirmed points back (`Restore`). A redemption released between the check and `OrderCreated` is still confirmed: the customer got the discount.
- **Activity** (for the 24-month erasure): profile changes, earning and redeeming.

## Projects and files

| Path | Role |
|---|---|
| `CoffeeShop.Loyalty.Contracts` | `ILoyaltyQueries` (`GetRedemptionAsync`, `GetCustomerContactAsync`, `GetGuestContactAsync`: the only way personal data leaves the module), `RedemptionDto`, `ContactDto`; `Events/PointsEvents.cs`: `PointsEarned`, `PointsReversed`, `RewardRedeemed` on `loyalty.points-events.v1` |
| `CoffeeShop.Loyalty/LoyaltyModule.cs` | module class (`EnabledByDefault = false`, provides `ILoyaltyQueries`) |
| `LoyaltyOptions.cs` | `PointsPerCurrencyUnit` 1, `ReservationTime` 15 min, `InactivityErasure` 730 days, `GuestContactRetention` 30 days, `HousekeepingInterval` 1 min, `TermsVersion` |
| `LoyaltyQueries.cs` | the query interface |
| `LoyaltyHousekeeping.cs` | releases unattached expired reservations, erases inactive customers, deletes expired guest contacts (logs `Retention: …`) |
| `Persistence/LoyaltyDbContext.cs` | the schema below; audit log for rewards |
| [[src/Modules/Loyalty/CoffeeShop.Loyalty/Features/Customers/README\|Features/Customers]] | profiles, guest contacts, `/me` and the counter lookup |
| [[src/Modules/Loyalty/CoffeeShop.Loyalty/Features/Points/README\|Features/Points]] | ledger, balances, handlers |
| [[src/Modules/Loyalty/CoffeeShop.Loyalty/Features/Rewards/README\|Features/Rewards]] | rewards and redemptions |
| `CoffeeShop.Loyalty.Tests` | `LoyaltyApp` (Postgres container, fake staff and customer issuers, no Kafka); `PointsTests`, `RewardTests`, `CustomerTests`, `PolicyMatrixTests` (every endpoint × every caller incl. a customer), `SchemaTests` |

## Data model (schema `loyalty`)

| Table | Notes |
|---|---|
| `customers` | id = customerId; `external_object_id` (unique, the token's `oid`), `home_store_id`, `first_name`, `email`, `phone` (unique), `card_code` (unique, random 12 chars), `marketing_consent`, `consent_at`, `terms_version`, `status` `Active`/`Erased`, `created_at`, `last_activity_at`, `erased_at` |
| `guest_contacts` | `order_id` unique, `email`, `phone`, `expires_at` (filled by online ordering, T37) |
| `points_ledger` | append-only: `store_id`, `customer_id`, `order_id`, `redemption_id`, `delta`, `reason` `Earn`/`Reverse`/`Redeem`/`Restore`/`Adjust`, `at` |
| `balances` | `customer_id` pk, `points` (Σ delta), `xmin`: two moves for one customer cannot both win |
| `orders` | what Loyalty knows of an order: customer, completed, net sales, refunded, points earned |
| `rewards` | store-scoped, audited: name, `points_cost`, `discount_type`, `discount_value`, `menu_item_id`, `is_active` |
| `redemptions` | copy of the reward's terms, `status` `Reserved`/`Confirmed`/`Released`, `order_id`, `reserved_at`, `expires_at`, `confirmed_at`, `released_at` |

The `Customers` migration drops the scaffold's `accounts` and `points_transaction` (never deployed: the module was off).

## Wiring

| | |
|---|---|
| Provides queries | `ILoyaltyQueries` (Ordering resolves it optionally; Notifications, T38) |
| Requires queries | none |
| Consumes | `OrderCompleted`, `OrderCreated`, `OrderPlaced`, `OrderCancelled` (Ordering), `RefundIssued` (Payments) |
| Publishes | `PointsEarned`, `PointsReversed`, `RewardRedeemed` |

References [[src/BuildingBlocks/CoffeeShop.Modularity/README|Modularity]], [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]], [[src/BuildingBlocks/CoffeeShop.Persistence/README|Persistence]] and [[src/BuildingBlocks/CoffeeShop.Security/README|Security]]. Related modules: [[src/Modules/Ordering/README|Ordering]], [[src/Modules/Payments/README|Payments]]. Retention: [[docs/go-live/data-retention|data retention]]. Module rules: [[src/Modules/README|Modules]].

Test: `dotnet test --project src/Modules/Loyalty/CoffeeShop.Loyalty.Tests` (Docker). End-to-end with the personal data scan: `LoyaltyScenarioTests` in [[tests/Integration/README|Integration tests]].
