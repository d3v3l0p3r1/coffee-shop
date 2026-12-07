# T21 · Barista display (KDS) UI

**Phase:** 2 · **Estimate:** M

## Goal
A large, glanceable screen where baristas see new tickets instantly, start and finish them with one tap, and notice delays.

## Plan refs
§4.2 (KDS real-time), §4.3 step 5, §6 (POS + KDS PWA), T03 KDS wireframes.

## Depends on
T19, T14 (KdsDevice), T15, T20 (shares the project and shell).

## Scope
**In:** `/kds` route in `src/Web/Pos`: columns, ticket cards, actions, timers, station filter, sounds, reconnect handling.
**Out:** printing kitchen tickets (not in MVP).

## Design
- Sign-in with a `KdsDevice` account; optional barista PIN (staff id recorded on actions when set; otherwise device id).
- On load: `GET /api/barista/tickets?status=active`; then SignalR `/hubs/kds` for `TicketCreated/Updated/Cancelled/Removed`. On reconnect: refetch. Connection state indicator (green / amber reconnecting / red offline > 10 s).
- Layout: three columns **New**, **In progress**, **Ready**; oldest first. Ticket card: big order number, ticket label, HERE/TO GO badge, age timer, lines (qty × size name, modifiers indented, notes highlighted), station tags.
- Timer colours: normal < 3 min, amber 3–5 min, red > 5 min (store-configurable later).
- Actions: tap card → Start; tap In-progress card → Ready; "Undo" toast for 10 s; long-press → Recall dialog (Ready/Done list).
- Station filter toggle All / Bar / Food (remembered per device in localStorage).
- Sounds: chime on new ticket, different tone on cancel (can be muted by Manager setting).
- Screen wake lock (Wake Lock API) to stop the display sleeping.

## Acceptance criteria
1. New ticket appears without user action within 2 s of payment, with a chime.
2. Start/Ready taps update all KDS screens of the store within 1 s.
3. Cancelled ticket shows struck through for 30 s with a distinct tone, then disappears.
4. After a 30 s network cut, the screen recovers and shows the correct ticket list without reload.
5. Readable from 2 m (font sizes validated on the real screen with the shop manager).

## Tests
bUnit for ticket card and timer colours; Playwright: ticket appears, start, ready, cancel, reconnect.
