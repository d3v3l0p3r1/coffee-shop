# T20 · Counter POS PWA (online mode)

**Phase:** 2 (payments screens wired in phase 3) · **Estimate:** L

## Goal
Cashiers take orders on a tablet: PIN switch, for-here/to-go, menu with modifiers, cart with live totals, send to payment, see order status. Offline capability is added in T30 on top of this.

## Plan refs
§4.2 (counter POS tablet PWA), §4.3, §6 front-end apps (Blazor WebAssembly, D3), §10.1 (for-here/to-go first; cash equal to card; no fee line), T03 wireframes.

## Depends on
T03, T14, T15, T16, T17, T18. Payment screens call T23/T24 (until then a dev stub, see below).

## Scope
**In:** Blazor WASM PWA `src/Web/Pos` (shared project with KDS, T21): auth, PIN switch, bootstrap, menu, modifiers, cart, quote, create order, payment screens (card, cash), orders list, cancel, receipt choice, "86" an item, offline banner placeholder.
**Out:** offline queue (T30); receipt rendering/printing internals (T26); day close screen (T27).

## Design

### Tech
- Blazor WebAssembly standalone, .NET 10, PWA template (service worker, manifest), **component library: MudBlazor** (design choice; FluentUI Blazor also fine — decide in the first PR and keep).
- Auth: `Microsoft.Authentication.WebAssembly.Msal`, app `coffeeshop-pos`, device account; staff token kept in memory only (never in localStorage); auto-lock to PIN screen after 2 min idle (configurable).
- API client: typed `HttpClient`s generated from the host's OpenAPI document (Kiota or NSwag), base URL = `https://api.<domain>`; handler adds `X-Staff-Token`.
- State: a small store (Fluxor or plain services with events). Cart lives client-side until "Pay".
- SignalR client for `/hubs/orders`.
- Hosting: static files in an ACA app (nginx-free: ASP.NET Core static host or Azure Static Web Apps — **design choice: ASP.NET Core minimal static host container**, keeps one deployment model).

### Screens and calls
| Screen | Calls |
|---|---|
| Start-up | `GET /bff/pos/bootstrap` (menu, store, roster); cache in IndexedDB (prepares T30) |
| PIN | `POST /api/catalog/staff/pin-sessions` |
| For here / to go | none (sets `consumptionMode`, required) |
| Menu + modifiers | local bootstrap data; validates min/max selections client-side for UX (server re-validates) |
| Cart | `POST /api/ordering/orders/quote` debounced 300 ms after each change; shows subtotal, tax, total |
| Pay → card / cash | `POST /api/ordering/orders` (client `orderId` = `Guid.CreateVersion7()`), then Payments: `POST /api/payments/terminal-payments` (T23) or `POST /api/payments/cash-payments` (T24) |
| Payment result | waits for order status `Paid` via hub (fallback poll `GET /orders/{id}` every 2 s); then receipt choice (T26) |
| Orders list | `GET /api/ordering/orders`; cancel `POST /orders/{id}/cancel`; refund entry point (T25) |
| 86 item | `PATCH /api/catalog/admin/items/{id}/availability` |

Before T23/T24 exist, the Pay button calls a **Development-only** Payments stub `POST /api/payments/dev/simulate-success { orderId }` that publishes a real `PaymentSucceeded` from Payments (feature flag `Payments:EnableDevStub`, never on in Prod). This allows the phase 2 exit demo.

### UX rules
- First step of every order is "For here / To go" (cannot add items before).
- Card and Cash buttons same size and prominence.
- Never show a surcharge or processing fee line.
- Touch targets ≥ 48 px; works in landscape 10–11"; text readable at arm's length.
- Allergen icon on items; tap shows allergens of item + selected options.
- Errors from the server (problem details) shown as plain messages; 409 unavailable item removes it from the cart with a notice.

## Acceptance criteria
1. A 2-drink to-go order (with modifiers) can be entered and sent to payment in < 30 s by a trained user.
2. Displayed totals always equal server totals (client never computes tax).
3. Staff switch with PIN works; idle auto-lock works; staff token is not persisted.
4. With the dev stub, an order placed on POS appears on the KDS (T21) in < 2 s (phase 2 exit criterion).
5. Lighthouse PWA installable on the chosen tablet; first load < 3 s on shop Wi-Fi, repeat load < 1 s from cache.
6. Playwright tests cover: PIN, for-here/to-go requirement, add item with modifiers, quote totals, create order, status update.

## Tests
bUnit component tests for modifier selection and cart; Playwright UI tests against the Aspire environment (T33 adds them to CI).
