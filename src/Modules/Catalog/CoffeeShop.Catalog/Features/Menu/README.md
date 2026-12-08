---
tags:
  - type/feature
  - module/catalog
  - status/final
  - phase/mvp
aliases:
  - Menu feature
---

# Catalog · Menu

Categories, items, sizes, modifier groups, combos, allergens, recipes and availability (task [[docs/plan/tasks/T16-catalog-module|T16]]). Part of [[src/Modules/Catalog/README|Catalog]]; endpoints are listed there. Images: [[src/Modules/Catalog/CoffeeShop.Catalog/Features/Images/README|Images]].

## Data model (schema `catalog`)

| Table | Type | Notes |
|---|---|---|
| `categories` | `Category` | store-scoped; delete = `is_active = false` |
| `menu_items` | `MenuItem` | store-scoped; `tax_category` and `station` as text, `allergens text[]` (lower case, sorted), `availability_reason` (`Manual`, `StockDepleted`, `StockRestored`) + `availability_note`, `is_deleted`, `version`, `image_path` |
| `menu_item_sizes` | `MenuItemSize` | pk `(menu_item_id, size_code)`, `price numeric(12,2)`, `sort_order` |
| `modifier_groups`, `modifier_options` | `ModifierGroup`, `ModifierOption` | store-scoped groups, check `0 ≤ min_select ≤ max_select`; options with `price_delta`, `allergens`, `is_available` |
| `menu_item_modifier_groups` | `MenuItemModifierGroup` | pk `(menu_item_id, group_id)`, `sort_order` |
| `combo_components` | `ComboComponent` | pk `(combo_item_id, component_item_id)`, optional `size_code`, `quantity > 0` |
| `recipe_lines` | `RecipeLine` | pk `(menu_item_id, size_code, ingredient_id)`, `quantity numeric(12,3)`, unit `g`/`ml`/`pcs` |
| `modifier_effects` | `ModifierEffect` | pk `(option_id, ingredient_id)`, `quantity_delta`, `replaces_ingredient_id` (oat milk replaces whole milk) |
| `depleted_ingredients` | `DepletedIngredient` | pk `(store_id, ingredient_id)`; filled by the stock event handlers of T29 |

Ingredient ids are plain UUIDs until the ingredient master data of T29. Every entity but `DepletedIngredient` is `[Audited]`; `MenuItem.Version` is `[AuditIgnore]`.

## Key files

| File | Role |
|---|---|
| `MenuModel.cs` | entities |
| `MenuValidator.cs` | input rules with field paths: name ≤ 60, description ≤ 300, tax category required, station (default `Bar`), ≥ 1 size, prices and deltas ≥ 0, `min ≤ max`, combo parts, recipe sizes, units and options |
| `MenuEndpoints.cs` | `GET /menu` and the item admin API; also `Collections.Sync` (children matched by key: update, add, remove) |
| `MenuSetupEndpoints.cs` | categories and modifier groups |
| `MenuPublisher.cs` | one transaction per write: save, raise `Version` of each affected item, add events and snapshot rows to the outbox, commit, invalidate the cache |
| `MenuReader.cs` | builds the `MenuDto`; `ETag` = hash of the content |
| `MenuCache.cs` | in-memory menu per store, invalidated by every write of this replica (Redis with T40) |
| `MenuContracts.cs` | request and response bodies of the admin API |

## Events

| Change | Published (key = item id) |
|---|---|
| item create/update/delete, a category rename, a modifier group change (every item using it) | `MenuItemChanged` with the full state (options carry `isAvailable` since T18, so Ordering refuses a sold-out option) and `Version + 1` |
| a size price changed | `PriceChanged` with the same version |
| availability | `MenuItemAvailabilityChanged` (reason `Manual`) with the same version |
| recipe or modifier effects (also for other items sharing the group) | `RecipeChanged` with `Version + 1` |

Each `MenuItemChanged` and `RecipeChanged` is also written to `catalog.menu-snapshot.v1` under `menu:{id}` / `recipe:{id}`; a deleted item writes tombstones for both keys, so a consumer rebuilds the current menu from that topic alone (tested). Stock-driven availability (`StockDepleted`, `StockAdjusted`) arrives with T29.

Test: `MenuValidatorTests`, `MenuApiTests`, `PolicyMatrixTests` in `CoffeeShop.Catalog.Tests`.
