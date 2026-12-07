# T22 · Back-office admin portal (MVP)

**Phase:** 2 (reports pages added in phase 3, inventory pages in phase 4) · **Estimate:** L

## Goal
Managers and the owner manage menu, store settings and staff, and (later) see reports and stock, in a desktop web app.

## Plan refs
§4.1 (shop manager, owner), §4.2, §6 (back-office: Blazor Server or WASM).

## Depends on
T14, T15, T16, T17. Later pages: T27, T28 (reports), T29 (inventory).

## Scope
**In:** Blazor WASM app `src/Web/Admin` (**design choice: WASM**, same stack as POS, static hosting), Entra sign-in (`coffeeshop-admin`, roles Manager/Owner/Admin); pages below.
**Out:** analytics dashboards (T39).

## Design — pages
| Page | API | Role |
|---|---|---|
| Menu: categories (drag to sort), items list with search/filter, item editor (sizes, prices, modifiers, allergens, calories, tax category, station, image upload, availability) | Catalog `/admin/*` | Manager |
| Modifier groups editor | Catalog | Manager |
| Recipes editor per item and size; modifier effects (needs ingredient list from Inventory `GET /api/inventory/ingredients`; until T29 exists, the page is hidden behind a flag) | Catalog `/admin/items/{id}/recipe`, Inventory | Manager |
| Store settings: hours, cash max bill, receipt footer, certificate number; tax rates (add future rate) and tax rule matrix | Catalog `/stores/*` | Owner/Admin (Manager read-only) |
| Staff: list, add, deactivate, reset PIN, role | Catalog `/staff/*` | Manager |
| Audit log viewer (filter by entity / user / date) | Catalog/Payments/Inventory `/admin/audit` | Owner |
| Reports (phase 3): Z reports, quarterly sales tax export, tips export | Payments (T27, T28) | Manager/Owner |
| Stock (phase 2): ingredients, levels, adjustments | Inventory (T29) | Manager |

UX: form validation mirrors server rules; server problem details mapped to fields; unsaved changes warning; tax-rule matrix shows the accountant sign-off date (stored in store settings note).

## Acceptance criteria
1. A manager can create the full launch menu (≈ 40 items) without developer help, including images and recipes.
2. Role rules enforced in UI and API (Manager cannot edit tax rates).
3. Every change is visible on POS within 2 s.
4. WCAG 2.2 AA basics: keyboard navigation and labels on all forms (full audit for the customer app in T37).

## Tests
bUnit for item editor validation; Playwright: create item with modifiers and image, change price, verify on POS.
