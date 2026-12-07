# T03 · POS and KDS UX wireframes

**Phase:** 0 · **Owner:** developer with UX sense + shop manager · **Estimate:** M

## Goal
Clickable or static wireframes for the counter POS, the barista display (KDS) and the minimal back-office, agreed with the shop manager, so UI tasks T20–T22 can build without guessing.

## Plan refs
§4.1 (actors), §4.3 (counter flow, offline), §10.1 (for-here/to-go first, cash, tips, no surcharge line), §6 front-end apps.

## Depends on
None. T01 D3 (Blazor) does not change wireframes.

## Scope
**In:** screens and flows listed below, on a 10–11" tablet (landscape) for POS, a 21–24" screen for KDS, desktop for admin.
**Out:** customer online app (phase 2, T37); visual design system (use a component library default, e.g. MudBlazor or FluentUI Blazor — pick in T20).

## Design — screens and flows

### POS (tablet, landscape)
1. **Staff PIN switch**: grid of staff names → 4–6 digit PIN pad. Current staff shown in header with a quick "switch" button.
2. **Order start**: first question is **"For here or to go?"** (two large buttons). Required before adding items (§10.1).
3. **Menu**: category tabs, item tiles (name, price, unavailable items hidden or greyed with reason), allergen icon.
4. **Item modifiers sheet**: size (required), milk, syrups (multi), extra shot (count), notes. Shows running price. Allergens listed.
5. **Cart panel**: lines with modifiers, qty +/-, remove, subtotal, tax, total. Combo lines visually grouped. Optional customer name for the cup (first name only, not stored after day close; see T18).
6. **Payment choice**: **Card** and **Cash** buttons of equal size (cash is never secondary, NYC law). No fee line ever.
7. **Card flow**: "Waiting for card on reader" with cancel; tip selection happens **on the PSP terminal**. Result: success / declined / timeout.
8. **Cash flow**: amount due (rounded down to the nickel, rounding shown), quick-tender buttons ($5, $10, $20, exact), change due, optional cash tip field.
9. **Receipt**: print / email / no receipt.
10. **Orders list**: today's orders with status (Pending, Paid, In progress, Ready/Completed, Cancelled), search by number; actions: reprint receipt, refund (Manager PIN), cancel unpaid.
11. **Offline banner**: visible when offline; shows queued orders count; card button shows "terminal offline mode" state from PSP.
12. **Day close** (Manager): cash count entry, expected vs counted, Z report preview, print.

### KDS (barista screen)
1. Ticket columns: **New**, **In progress**, **Ready** (Ready auto-clears after 2 min).
2. Ticket card: order number, cup name, "HERE/TO GO" badge, age timer (turns amber at 3 min, red at 5 min — configurable), lines with modifiers in large font, station tag (bar / food).
3. Actions: tap ticket → **Start** (InProgress) → **Ready**. Undo for 10 seconds.
4. Station filter: All / Bar / Food.
5. Connection lost indicator.

### Back-office (desktop)
Menu items, categories, modifiers, prices, availability, images, recipes; store settings (tax, hours, cash max bill); staff list and roles; reports (Z, quarterly tax export); ingredients and stock adjustments.

## Acceptance criteria
1. Wireframes (Figma, Penpot or PNG/PDF) for every screen above, stored or linked in `docs/ux/`.
2. The counter happy path (start → items → card or cash → receipt) can be walked through in under 30 seconds for a 2-drink order by the shop manager on paper/prototype.
3. Shop manager signs off POS and KDS flows.
4. Each screen lists the API calls it needs (names from T16, T18, T19, T23–T27) in a short table.

## Tests
Usability walk-through with 2 staff members; notes recorded.

## Open points
- Receipt printer model (T02 B5) affects print preview layout.
