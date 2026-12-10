---
tags:
  - type/tests
  - layer/web
aliases:
  - Web tests
---

# tests/Web

Unit and component tests of the PWAs, no Docker, run by the `unit` CI job. Part of [[tests/README|tests]].

| Project | What |
|---|---|
| `CoffeeShop.Pos.Tests` | bUnit + xUnit v3 for [[src/Web/CoffeeShop.Pos/README\|Pos]]: `ModifierSelectionTests` (min/max, choose-one, sold-out options, allergens), `CartTests` (mode first, one debounced quote, server totals, sold-out removal, failures), `StaffSessionTests` (idle lock, expiry, staff header, 401 locks), `ComponentTests` (modifier picker, mode chooser, cart totals and Card/Cash), `TicketBoardTests` (KDS columns and station filter, timer colours, server clock, chime and cancel tone, cancelled for 30 s, tap actions, reconnect re-read), `CheckoutTests` (card payments: reader choice, order-not-ready retry with a new payment id, decline and timeout text, cancel, T23; cash: rounding, change and tip, opening the drawer, too little cash, a closed drawer, paper slips, T24), `RefundTests` (refund estimate on the T18 example, what is left after a refund, the refund page for a manager and a cashier, T25), `ReceiptTests` (receipt layout with taxable marks, tax line, rounding, tip and change; refund receipt; print opens the print dialog; email sends the address once; not issued yet, T26), `DayCloseTests` (today's X report and closing the day as a manager; a cashier is sent to a manager, T27), `KdsComponentTests` (ticket card, timer colours, tap and long press, the `/kds` page: filter restored, chime, mute, connection dot) |

| `CoffeeShop.Admin.Tests` | bUnit + xUnit v3 for [[src/Web/CoffeeShop.Admin/README\|Admin]]: `ItemFormTests` (the same rules as Catalog's validator, request mapping, unsaved-change fingerprint), `PageTests` (item editor validation, save, server field errors; store page read-only for a manager; owner-only audit and Owner role), `DayCloseTests` (day close page: blockers, close, an owner's reopen, PDF and tips downloads, T27), `SalesTaxTests` (sales tax page: the current quarter, warnings, CSV download, an owner's review note, NY quarters, T28) on `FakeApi` and `FakeSession` (`AdminTestHost.cs`) |

POS: API calls go to a `StubHandler`; time is a `FakeTimeProvider`; the KDS hub and browser services are `FakeFeed` and `FakeDevice` (`KdsFakes.cs`).

Test: `dotnet test --project tests/Web/CoffeeShop.Pos.Tests`, `dotnet test --project tests/Web/CoffeeShop.Admin.Tests`
