---
tags:
  - type/project
  - layer/web
  - status/online-only
  - phase/mvp
aliases:
  - POS
  - Counter POS
---

# CoffeeShop.Pos

The counter POS: a Blazor WebAssembly PWA for a 10–11" tablet in landscape (task [[docs/plan/tasks/T20-counter-pos-pwa|T20]], wireframes T03). Online only: the offline queue is T30. Served by [[src/Web/CoffeeShop.Pos.Host/README|Pos.Host]]. Part of [[src/Web/README|Web]].

## Flow

1. Start-up: `GET /bff/pos/bootstrap` (menu, store, roster) with the device token.
2. PIN screen: pick a name, enter the PIN → `POST /api/catalog/staff/pin-sessions`; the staff token stays in memory.
3. **For here / To go** first (no menu before it).
4. Menu by category; a tap opens the modifier dialog (size, groups with min/max checked on the client, quantity, note, allergens of item + options). Items without choices are added with one tap.
5. Cart: `POST /api/ordering/orders/quote` 300 ms after the last change; subtotal, tax and total are the server's. A 409 with sold-out items removes them with a notice.
6. Card / Cash (same size, no fee line): `POST /api/ordering/orders` with the cart's UUIDv7 order id (a retry is the same order), then the Development payment stub, then wait for `Paid` (hub, poll every 2 s). Receipt choice: print and email arrive with T26.
7. Orders: today's orders, filter by status, live status from `/hubs/orders`, cancel (a paid order needs a manager, T25).
8. 86: the ⃠ toggle on the menu turns a tap into "sold out / back" (`PATCH /api/catalog/admin/items/{id}/availability`).

## Files

| File | Role |
|---|---|
| `Program.cs` | reads `/client-config.json`, registers MudBlazor, device sign-in (MSAL or development issuer), the API client and app state |
| `Orders/PosState.cs` | bootstrap data and modifier groups; local 86 update |
| `Orders/Cart.cs` | lines, mode, order id, debounced server quotes, sold-out removal |
| `Orders/ModifierSelection.cs` | choices for one item; min/max and allergens |
| `Orders/Checkout.cs` | create → pay (stub) → wait for Paid; a changed total or a cancelled order gets a new order id |
| `Layout/MainLayout.razor` | app bar (store, staff, Lock, offline placeholder), bootstrap and PIN gates, idle touch tracking |
| `Components/` | `PinScreen`, `ModeChooser`, `MenuGrid`, `ModifierPicker` / `ModifierDialog`, `CartPanel`, `PaymentScreen` |
| `Pages/` | `NewOrder` (`/`), `Orders` (`/orders`), `Authentication` (MSAL callbacks) |
| `wwwroot/` | `index.html`, manifest (landscape), service worker (caches the app shell when published), `css/app.css` (48 px+ touch targets) |

Elements carry `data-test` attributes for the bUnit and Playwright tests.

Tests: [[tests/Web/README|tests/Web]], [[tests/E2E/README|tests/E2E]].
