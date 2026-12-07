# T41 · Full inventory: suppliers, purchase orders, stock counts, costs

**Phase:** 6 · **Estimate:** L

## Goal
Managers run stock properly: suppliers, purchase orders from low-stock suggestions, receiving deliveries against POs, periodic stock counts with variance, waste tracking, and ingredient costs for margins.

## Plan refs
§4.2 (full inventory phase 2; low-stock alerts, purchase orders to suppliers), §6 Inventory row (suppliers phase 2).

## Depends on
T29, T38 (alerts), T39 (margins).

## Scope
**In:** suppliers; ingredient pack sizes and unit cost; purchase orders (draft → sent → partially received → received/cancelled); reorder suggestions (threshold, par level, average daily usage); receiving creates `Delivery` movements; count sessions (freeze snapshot, enter counts, approve → `Count` movements, variance report); waste reasons; cost history (weighted average cost).
**Out:** EDI/API integration with suppliers (PO sent as PDF by email from Notifications).

## Design (additions to `inventory` schema)
```
suppliers (id, store_id, name, email, phone, lead_time_days, is_active)
ingredient_suppliers (ingredient_id, supplier_id, pack_size numeric(12,3), pack_unit, pack_price numeric(12,2), is_preferred)
purchase_orders (id, store_id, supplier_id, status, ordered_at, expected_at, total, created_by)
purchase_order_lines (po_id, ingredient_id, packs int, pack_price, received_packs int)
count_sessions (id, store_id, status -- Open | Submitted | Approved, started_at, approved_by)
count_lines (session_id, ingredient_id, expected_qty, counted_qty)
ingredient_costs (ingredient_id, effective_from, unit_cost numeric(12,4))
```
Events: reuse `StockAdjusted` for deliveries/counts (no new topics — topic budget, T07).

## Acceptance criteria
1. Reorder suggestion lists ingredients below par with quantity rounded up to pack sizes per preferred supplier.
2. PO email PDF sent to the supplier; receiving updates stock and cost.
3. Count session variance report and approval produce `Count` movements and audit entries.
4. Item cost (recipe × cost) available via API for analytics.
