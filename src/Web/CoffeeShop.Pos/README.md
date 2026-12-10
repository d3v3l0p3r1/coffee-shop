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

The counter POS: a Blazor WebAssembly PWA for a 10–11" tablet in landscape (task [[docs/plan/tasks/T20-pos-pwa|T20]], wireframes T03), and on `/kds` the barista display (KDS, task [[docs/plan/tasks/T21-kds-ui|T21]]). Online only: the offline queue is T30. Served by [[src/Web/CoffeeShop.Pos.Host/README|Pos.Host]]. Part of [[src/Web/README|Web]].

## Flow

1. Start-up: `GET /bff/pos/bootstrap` (menu, store, roster) with the device token. Reloaded (ETag) when `/hubs/orders` sends `MenuChanged` (a back-office change, within 2 s) and after a hub reconnect.
2. PIN screen: pick a name, enter the PIN → `POST /api/catalog/staff/pin-sessions`; the staff token stays in memory.
3. **For here / To go** first (no menu before it).
4. Menu by category; a tap opens the modifier dialog (size, groups with min/max checked on the client, quantity, note, allergens of item + options). Items without choices are added with one tap.
5. Cart: `POST /api/ordering/orders/quote` 300 ms after the last change; subtotal, tax and total are the server's. A 409 with sold-out items removes them with a notice.
6. Card / Cash (same size, no fee line): `POST /api/ordering/orders` with the cart's UUIDv7 order id (a retry is the same order), then for Card `POST /api/payments/terminal-payments` on the reader paired with this device (or the only one; retried while Payments returns order-not-ready, a new payment id per attempt) with a "Tap, insert or swipe" prompt and a cancel button, for Cash the tender screen (T24, below); then wait for `Paid` (hub, poll every 2 s, also polling the card payment so a decline or timeout shows its reason). The paid screen shows the card brand, last 4 and tip. Receipt choice (T26): Print (Payments records it, the receipt is rendered from its document and printed with the browser's print dialog on the tablet's receipt printer; the vendor SDK comes once the model is chosen, T02 B5), Email (Payments sends the PDF; the address is not kept) or No receipt, then Next order.
   Cash (T24): the cash due is the total rounded down to the store's nickel (`Cash rounding −0.03` shown), quick tender Exact / $5 / $10 / $20 / $50 / $100 or a typed amount, a warning for bills above the store's `cashMaxBill`, the change in large type, "customer keeps no change" records it as a tip. Without an open drawer the screen asks for the float and opens it. `POST /api/payments/cash-payments` (retried while order-not-ready); the paid screen shows the change.
   Paper slips (a manager signed in): "Enter a paper slip" with the slip's time (the shop's wall clock) and number; cash only; the order and the cash carry `recordedAt`, so they land on that day and never on the barista display.
7. Orders: today's orders, filter by status, live status from `/hubs/orders`, cancel (a paid order needs a manager and is refunded automatically), and for managers a Refund button on paid, making and done orders (T25); a Receipt button on the same orders to reprint or email the sale and refund receipts (`/orders/{id}/receipt`, T26).
8. Drawer (`/drawer`): the register's drawer, opened with a float; expected cash (float + cash sales + paid in − paid out); a manager records paid in / paid out with a reason and counts and closes it (variance shown). Cash refunds of cancelled paid orders are listed with a Pay out button (manager); cash refunds show as their own line.
9. Refund (`/orders/{id}/refund`, manager): the whole order or some units per line, the tip optionally, a reason; back to the card, or cash from the drawer (cash for a card payment: owner). The estimate follows Payments' rules; the server's amount is shown after.
9. 86: the ⃠ toggle on the menu turns a tap into "sold out / back" (`PATCH /api/catalog/admin/items/{id}/availability`).

## Barista display (`/kds`)

A device opened on `/kds` is a barista display: in Development the device token gets the `KdsDevice` role instead of `PosDevice` (the path at load decides; a device is one or the other). Built for a 21"+ screen in landscape, readable from 2 m.

1. Start-up: `GET /api/barista/tickets?status=active`, then `/hubs/kds` (`TicketCreated`, `TicketUpdated`, `TicketCancelled`, `TicketRemoved`). The hub client retries forever (1–5 s) and every (re)connect re-reads the list, so a network cut of any length ends with the right tickets without a reload. The hub pings every 5 s and the client times out after 15 s of silence.
2. Bar: connection dot (green live, amber reconnecting, red when disconnected for more than 10 s), store, open count, station filter All / Bar / Food (localStorage `kds.station`), Recall, sound state, optional PIN.
3. Columns New, In progress, Ready, oldest first. Card: order number, cup name, HERE / TO GO, age timer (amber from 3 min, red from 5 min; Ready stops the timer), lines as `qty × size name`, modifiers indented, notes highlighted, station tags. Timers use the server's clock (`Date` header of the list).
4. Tap a New card → start; tap an In-progress card → ready. A snackbar offers **Undo** for 10 s (`409` when the event has already left: "use Recall").
5. Long-press a card (600 ms) or the Recall button: Ready and Done tickets of the last 30 min (`status=recent`); a tap puts one back in Ready.
6. A cancelled ticket stays struck through for 30 s in its column, then leaves.
7. Sounds (Web Audio, no files): a two-note chime for a new ticket of the display's station, two low buzzes for a cancel. Browsers allow sound only after a first touch, so the bar says "Tap to enable sound" until then. A Manager or Owner signed in with their PIN can mute the display (localStorage `kds.muted`).
8. Optional barista PIN: actions then carry the staff id instead of the device's. Screen Wake Lock keeps the display on (taken again when the tab shows).

## Files

| File | Role |
|---|---|
| `Program.cs` | reads `/client-config.json`, registers MudBlazor, device sign-in (MSAL or development issuer; POS or KDS role by path), the API client and app state |
| `Orders/PosState.cs` | bootstrap data and modifier groups; local 86 update |
| `Orders/Cart.cs` | lines, mode, order id, paper-slip time, debounced server quotes, sold-out removal |
| `Orders/ModifierSelection.cs` | choices for one item; min/max and allergens |
| `Orders/RefundForm.cs` | refund screen state: units left per line, amount and tip left, the estimate, the request (one refund id per form) |
| `Orders/Checkout.cs` | create → card on the reader or the cash tender step (rounding, drawer, change and tip) → wait for Paid; a changed total or a cancelled order gets a new order id |
| `Kds/TicketBoard.cs` | the display's state: tickets per column, station filter, timers and colours, sounds to play, cancelled tickets for 30 s, connection level, re-read on (re)connect |
| `Kds/KdsDevice.cs` | `IKdsDevice` (sounds, wake lock, settings) on `wwwroot/js/kds.js` |
| `Layout/KdsLayout.razor`, `Layout/KdsTheme.cs` | dark, high-contrast layout of the display |
| `Components/Kds/` | `TicketCard` (tap / long press), `RecallDialog`, `KdsPinDialog` |
| `Layout/MainLayout.razor` | app bar (store, staff, Lock, offline placeholder), bootstrap and PIN gates, idle touch tracking |
| `Components/` | `PinScreen`, `ModeChooser`, `MenuGrid`, `ModifierPicker` / `ModifierDialog`, `CartPanel` (with the manager's paper-slip switch), `PaymentScreen`, `CashTender`, `ReceiptView` (the receipt as printed, from Payments' document), `ReceiptActions` (Print and Email), `Pair` |
| `Pages/` | `NewOrder` (`/`), `Orders` (`/orders`), `Drawer` (`/drawer`), `Refund` (`/orders/{id}/refund`), `Receipt` (`/orders/{id}/receipt`), `DayClose` (`/day-close`, manager: today's X report, blockers, Close the day; T27), `Kds` (`/kds`), `Authentication` (MSAL callbacks) |
| `wwwroot/` | `index.html`, manifest (landscape), service worker (caches the app shell when published), `css/app.css` (48 px+ touch targets; `kds-*` display styles), `js/kds.js` |

Elements carry `data-test` attributes for the bUnit and Playwright tests.

Tests: [[tests/Web/README|tests/Web]], [[tests/E2E/README|tests/E2E]].
