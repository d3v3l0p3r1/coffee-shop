---
tags:
  - type/feature
  - module/loyalty
  - status/final
  - phase/2
aliases:
  - Loyalty rewards
---

# Loyalty · Rewards

Rewards of a store and their redemption (task [[docs/plan/tasks/T36-customer-identity-and-loyalty|T36]]). Part of [[src/Modules/Loyalty/README|Loyalty]]; the API is listed there.

| File | Role |
|---|---|
| `RewardModel.cs` | `Reward` (store-scoped, audited), `Redemption` (copies the reward's terms; `ToDto()` for `ILoyaltyQueries`) |
| `RewardContracts.cs` | `RewardRequest`, `RewardDto`, `RedeemRequest` |
| `RewardEndpoints.cs` | rewards list, redeem (touches the balance row so two redeems cannot spend the same points), release, `/admin/rewards` CRUD with validation |

A reservation without an order expires after `Modules:Loyalty:ReservationTime` (15 min, `LoyaltyHousekeeping`); once `OrderCreated` attaches it, the order decides.
