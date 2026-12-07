# T16 · Catalog module (menu, modifiers, recipes, availability, images)

**Phase:** 2 · **Estimate:** L

## Goal
Managers maintain the menu (categories, items, sizes, modifiers, combos, prices, allergens, recipes, images), POS reads it fast, and every change reaches other modules as events. Items become unavailable automatically when a required ingredient runs out.

## Plan refs
§6 Catalog row, §4.2 menu feature, §8.1, §10.1 (TaxCategory per item, combos, allergens, optional calories, dual pricing only if D15 changes), §7.2 topics.

## Depends on
T06, T07, T09, T14, T15. T17 (stores) lives in the same module.

## Scope
**In:** data model, admin CRUD API, menu read API, availability (manual + automatic), recipe (BOM) editing, image upload, events and snapshot topic.
**Out:** store settings and tax config (T17); staff (T14); ingredient master data and stock (T29); admin UI (T22).

## Design

### Data model (`catalog` schema)
```
categories           (id, store_id, name, sort_order, is_active)
menu_items           (id, store_id, category_id, name, description, tax_category, station,
                      is_combo, image_path, calories null, allergens text[],
                      is_available, availability_reason null, is_deleted, version int, created_at, updated_at)
menu_item_sizes      (menu_item_id, size_code, name, price numeric(12,2), sort_order)   pk(menu_item_id,size_code)
modifier_groups      (id, store_id, name, min_select, max_select)
modifier_options     (id, group_id, name, price_delta numeric(12,2), allergens text[], is_available, sort_order)
menu_item_modifier_groups (menu_item_id, group_id, sort_order)
combo_components     (combo_item_id, component_item_id, size_code, quantity)
recipe_lines         (menu_item_id, size_code, ingredient_id, quantity numeric(12,3), unit)   -- unit g|ml|pcs
modifier_effects     (option_id, ingredient_id, quantity_delta numeric(12,3), replaces_ingredient_id null)
depleted_ingredients (store_id, ingredient_id, depleted_at)   -- local view of Inventory state
```
Examples: size codes `S`,`M`,`L`; modifier group "Milk" (min 0, max 1) with option "Oat milk" (+$0.75, effect: replaces `whole-milk` with `oat-milk` same quantity); "Extra shot" (+$1.00, effect: +18 g espresso beans).

### Validation rules
- At least one size; prices ≥ 0; `min_select ≤ max_select`; required group has `min_select ≥ 1`.
- Combo: components must exist and not be combos; combo `tax_category` is informational (Ordering decides taxability, T18).
- `tax_category` required (enum from T07). Station required (`Bar` default for drinks).
- Name max 60 chars, description max 300.

### API (`/api/catalog/...`)
| Method | Path | Role | Notes |
|---|---|---|---|
| GET | `/menu` | Device, Manager (Customer/anonymous in phase 2) | Full menu for the caller's store, only active categories, non-deleted items, with availability; `ETag` = max version; supports `If-None-Match`. |
| GET | `/admin/items?categoryId=` , `/admin/items/{id}` | Manager | includes unavailable and recipe data |
| POST/PUT/DELETE | `/admin/items[/{id}]` | Manager | delete = soft delete (`is_deleted`) |
| POST/PUT/DELETE | `/admin/categories[/{id}]`, `/admin/modifier-groups[/{id}]` | Manager | |
| PATCH | `/admin/items/{id}/availability` | Cashier (quick "86" from POS), Manager | `{ isAvailable, reason }` |
| PUT | `/admin/items/{id}/recipe` | Manager | full replace of recipe lines per size and modifier effects |
| POST | `/admin/items/{id}/image` | Manager | multipart, JPEG/PNG/WebP ≤ 5 MB → resized to 800 px and 200 px WebP, stored in blob `menu-images/{storeId}/{itemId}/{hash}.webp` |

### Events (via outbox, T09)
| When | Publish |
|---|---|
| Any item/size/modifier/allergen change | `MenuItemChanged` (full state, `version+1`) for each affected item (a modifier group change publishes for every item using it) |
| Price change | `PriceChanged` + `MenuItemChanged` |
| Availability change | `MenuItemAvailabilityChanged` + `MenuItemChanged` |
| Recipe change | `RecipeChanged` |
| Every one of the above | also write the latest full state to `catalog.menu-snapshot.v1` (key `menu:{id}` / `recipe:{id}`); a delete writes a tombstone (null value) |

### Consumed events (`inventory.stock-events.v1`) — active from phase 2
In MVP there is no Inventory module (T29 moved to phase 2); staff mark items sold out by hand with `PATCH /admin/items/{id}/availability` (also from the POS). Build the handlers below when T29 lands.
| Event | Handling |
|---|---|
| `StockDepleted` | insert `depleted_ingredients`; for every item whose recipe (any size) needs the ingredient as a **base** line (not only via an optional modifier), set unavailable with reason `StockDepleted`; options whose effect needs it become unavailable. |
| `StockAdjusted` with `QuantityOnHand > 0` | delete from `depleted_ingredients`; re-enable items/options that were auto-disabled with reason `StockDepleted` and no longer depend on any depleted ingredient (reason `StockRestored`). Items disabled manually stay disabled. |
| `StockLevelLow` | no state change (shown in admin as a warning via Inventory API). |

### Caching
In-memory cache of the `/menu` response per store, invalidated on any change in this replica (single replica in MVP; Redis in T40 when scaling out). The host serves images from blob with long cache headers (no CDN at launch).

## Acceptance criteria
1. A manager creates "Latte" with sizes S/M/L, milk and syrup modifiers, allergens and a recipe; the POS menu shows it within 2 s (event + cache).
2. Invalid input returns 400 problem details with field errors for every rule above.
3. (Phase 2, with T29) `StockDepleted` for oat milk makes "Oat milk" option unavailable but "Latte" stays available; `StockDepleted` for espresso beans makes all espresso drinks unavailable; a later `StockAdjusted` restores only items that were auto-disabled.
4. Every change produces the right events with increasing `version`; consumers can rebuild the full menu from `catalog.menu-snapshot.v1` alone.
5. `GET /menu` p95 < 50 ms from cache; 304 when unchanged.
6. Image upload stores two resized WebP files and returns their URLs.
7. All admin changes are audited (T14).

## Tests
Unit: validation, auto-availability logic. Integration: API CRUD, event emission (outbox assertions), consumer idempotency for the three stock events, snapshot rebuild test.

## Open points
- D15 dual pricing: if chosen, add `cash_price` to `menu_item_sizes` and to `MenuItemChanged` (optional field).
