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
| `CoffeeShop.Pos.E2ETests` | Playwright (.NET): PIN sign-in and a wrong PIN, Lock, for here / to go first, Latte with size and modifiers, the server's totals, pay (Development stub), the ticket on the barista display within 2 s (phase 2 exit), order status pushed to the orders list as the barista starts and finishes it |

Needs Docker and a Chromium: install Playwright's (`pwsh tests/E2E/CoffeeShop.Pos.E2ETests/bin/Debug/net10.0/playwright.ps1 install chromium`) or set `PLAYWRIGHT_CHROMIUM_EXECUTABLE`. Without a browser the tests are skipped. Demo data comes from [[tools/DevSeed/README|DevSeed]].

Test: `dotnet test --project tests/E2E/CoffeeShop.Pos.E2ETests`
