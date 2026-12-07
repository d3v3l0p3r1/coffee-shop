# T37 · Online pre-order and pay (customer PWA)

**Phase:** 6 · **Estimate:** L

## Goal
Customers browse the menu on their phone, order ahead, pay online by card (Apple Pay / Google Pay), and get the order ready for pickup; the order flows to the KDS like a counter order.

## Plan refs
§4.2 (online pre-order, phase 2), A3, D2, §6 (customer web PWA), §10 (External ID, guest checkout, PSP hosted fields), §10.1 (online card-only allowed; in-store "pay at table" must offer cash; WCAG 2.2 AA), §7.

## Depends on
T36, T18, T23, T19, T15, T32 (consider adding Front Door for caching/WAF when online ordering opens to the public).

## Scope
**In:** Blazor WASM PWA `src/Web/Customer`; anonymous menu read; online channel in Ordering; online card payments via Stripe Payment Element/hosted fields; pickup time; order status page; guest checkout; accessibility.
**Out:** native apps (phase 3+); delivery (T43).

## Design
- **Ordering changes:** `channel=Online`; new field `pickupAt` (ASAP or a slot; slot capacity per 15 min configurable); online orders default `consumptionMode=ToGo` (customer can choose "eat here" → DineIn tax). Customer role may create orders only for itself (`customerId` = token) or as guest (no token, `guestContact` sent to Loyalty `guest_contacts` via the API, not stored in Ordering).
- **Payments changes:** `POST /api/payments/online-payments { paymentId, orderId }` → creates a Stripe PaymentIntent (`automatic_payment_methods`, Apple Pay/Google Pay) and returns `clientSecret`; client confirms with Stripe.js Payment Element (JS interop). Webhook `payment_intent.succeeded` → `PaymentSucceeded` as in T23. Card data only in Stripe's iframe (SAQ A for online).
- **Status:** SignalR group `order:{orderId}` (T18) — customer sees Paid → In progress → Ready.
- **Menu:** anonymous `GET /api/catalog/menu?storeId=` cached in the host (30 s, ETag), or at Front Door if added; unavailable items hidden.
- **Store-open check:** online ordering only during opening hours minus a cutoff; owner switch "pause online orders" in admin (KDS overload).
- **KDS:** online tickets show "ONLINE" and pickup time; not shown before `pickupAt − prep buffer` (configurable).
- **Accessibility:** WCAG 2.2 AA (labels, contrast, focus order, target size, keyboard, screen reader tested with VoiceOver/TalkBack); axe-core checks in Playwright.

## Acceptance criteria
1. Guest and signed-in customers can order and pay with Stripe test cards and Apple Pay/Google Pay test mode; order appears on KDS at the right time.
2. Abandoned payment: order cancelled after 15 min, nothing on KDS.
3. Tax is computed by the same rules (to-go vs eat-here).
4. Status page updates live through Ready.
5. axe-core reports 0 serious/critical issues; manual screen-reader test passed.
6. If a "pay at table in store" flow is ever added, it offers "pay cash at counter" (law) — documented as a rule in the ADR.
