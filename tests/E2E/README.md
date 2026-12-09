---
tags:
  - type/tests
  - layer/e2e
aliases:
  - E2E tests
---

# tests/E2E

Browser tests of the PWAs against the whole local system started from the AppHost on empty containers (`CoffeeShop:PersistData=false`). Not in CI yet (T33 adds them). Part of [[tests/README|tests]].

| Project | What |
|---|---|
| `CoffeeShop.Pos.E2ETests` | Playwright (.NET): PIN sign-in and a wrong PIN, Lock, for here / to go first, Latte with size and modifiers, the server's totals, pay by card on the fake reader, a cash sale (rounded down, the drawer opened from the tender screen, the change, the drawer's expected cash, T24), the ticket on the barista display within 2 s (phase 2 exit), order status pushed to the orders list as the barista starts and finishes it. `KdsTests` (T21): a paid order on the `/kds` screen within 2 s with a chime, taps reaching a second display within 1 s, recall, a cancel struck through with its own tone and gone after 30 s, recovery from a 30 s network cut without a reload (browser offline mode plus a routed WebSocket the test closes). `AdminTests` (T22): a manager creates an item with a size, a modifier group, an allergen and a picture in the back office, then changes its price; an open POS shows each change within 2 s |

Needs Docker and a Chromium: install Playwright's (`pwsh tests/E2E/CoffeeShop.Pos.E2ETests/bin/Debug/net10.0/playwright.ps1 install chromium`) or set `PLAYWRIGHT_CHROMIUM_EXECUTABLE`. Without a browser the tests are skipped. Demo data comes from [[tools/DevSeed/README|DevSeed]].

Test: `dotnet test --project tests/E2E/CoffeeShop.Pos.E2ETests`
