---
tags:
  - type/feature
  - module/loyalty
  - status/final
  - phase/2
aliases:
  - Loyalty points
---

# Loyalty · Points

The points ledger and the event handlers (task [[docs/plan/tasks/T36-customer-identity-and-loyalty|T36]]). Part of [[src/Modules/Loyalty/README|Loyalty]].

| File | Role |
|---|---|
| `PointsModel.cs` | `PointsEntry` (append-only), `Balance` (`xmin`), `LoyaltyOrder` (net sales, refunded, points earned per order), `PointsReason` |
| `Ledger.cs` | `MoveAsync` (entry + balance in one unit of work), `GetAsync` (points and available points), `PointsFor` (⌊net × rate⌋) |
| `PointsHandlers.cs` | `OrderCompleted` and `RefundIssued` move an order's points to its target and publish `PointsEarned` / `PointsReversed`; `OrderCreated` attaches a reserved reward, `OrderPlaced` confirms it (`RewardRedeemed`), `OrderCancelled` releases it or restores its points |

Handlers run in the inbox transaction, so each message changes points once; the tests deliver every event twice.
