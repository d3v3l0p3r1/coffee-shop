# T29 · Inventory module (basic): ingredients, recipe deduction, low stock

**Phase:** 6 (phase 2 features; moved out of MVP on 7 Dec 2026 because of the one-developer team). Until then, staff mark items sold out by hand (T16). · **Estimate:** M–L

## Goal
Stock of each ingredient goes down automatically by recipe when orders complete, managers record deliveries, counts and waste, and the system raises low-stock and depleted signals so Catalog can hide items that cannot be made.

## Plan refs
§4.2 (ingredient-level inventory: basic in MVP; low-stock alerts), §4.3 step 6, §6 Inventory row, §8.1 (ledger style), §10 audit (append-only ledger), §15 phase 4.

## Depends on
T06, T07, T09, T14, T16 (`RecipeChanged`), T18 (`OrderCompleted`).

## Scope
**In:** ingredients, stock ledger, recipe replica, deduction handler, adjustments, thresholds, events, admin API, admin pages (in T22 app).
**Out:** suppliers and purchase orders (T41); notifications to phone/email (T38; MVP shows alerts in admin + Azure Monitor).

## Design

### Data model (`inventory` schema)
```
ingredients (id pk, store_id, name, unit text -- g | ml | pcs, reorder_threshold numeric(12,3),
  is_active, created_at, updated_at)
stock_levels (store_id, ingredient_id, quantity_on_hand numeric(12,3), state text -- Ok | Low | Depleted,
  updated_at, pk(store_id, ingredient_id))                   -- projection of the ledger
stock_movements (id pk, store_id, ingredient_id, delta numeric(12,3), reason text --
  OrderDeduction | Delivery | Count | Waste | Correction | RefundReturn,
  order_id null, staff_id null, note null, at)                -- append-only, no UPDATE/DELETE (DB trigger)
recipe_replicas (store_id, menu_item_id, version, payload jsonb, pk(store_id, menu_item_id))
```
`stock_levels` is updated in the same transaction as each movement.

### Deduction (`OrderCompleted` handler)
For each line × quantity: take the recipe for (`menuItemId`, `sizeCode`); apply each selected modifier's effects (`QuantityDelta` adds; `ReplacesIngredientId` moves that base quantity to the new ingredient); for combos use component recipes. Sum per ingredient and write one `OrderDeduction` movement per ingredient. Missing recipe → deduct nothing, metric `inventory.missing_recipe` + warning (do not fail the handler). Stock may go negative (sales are never blocked by inventory); negative counts as Depleted.

### State changes and events
After each movement, recompute state: `Depleted` if qty ≤ 0, `Low` if qty ≤ threshold, else `Ok`. Publish on **state transitions only**: → Low: `StockLevelLow`; → Depleted: `StockDepleted`. Manual adjustments always publish `StockAdjusted` (with new quantity) so Catalog can restore items (T16).

### API (`/api/inventory/...`)
| Method | Path | Role |
|---|---|---|
| GET | `/ingredients`, `/ingredients/{id}` | Manager (also used by recipe editor) |
| POST/PUT | `/ingredients[/{id}]` | Manager |
| GET | `/stock?state=Low` | Manager, Cashier (read) |
| POST | `/stock/adjustments` `{ id, ingredientId, delta or countedQuantity, reason, note }` | Manager (Count sets absolute: delta = counted − current) |
| GET | `/stock/movements?ingredientId=&from=&to=` | Manager |

## Acceptance criteria
1. Completing an order of 2 × oat latte M deducts espresso beans and oat milk (not whole milk) by exactly the recipe amounts.
2. Crossing the threshold publishes one `StockLevelLow`; reaching 0 publishes one `StockDepleted`; Catalog makes the affected items unavailable (end-to-end test with T16).
3. A delivery adjustment publishes `StockAdjusted` and Catalog restores auto-disabled items.
4. Replaying the same `OrderCompleted` does not deduct twice.
5. `stock_movements` rejects UPDATE/DELETE at DB level.
6. Admin pages show stock with Low/Depleted highlighting and allow count/delivery/waste entry.

## Tests
Unit: deduction calculator (modifiers, replacements, combos). Integration: handler idempotency, event emission on transitions only, ledger immutability.
