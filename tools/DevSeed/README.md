---
tags:
  - type/tool
  - phase/mvp
aliases:
  - DevSeed
---

# DevSeed

`dotnet run --project tools/DevSeed [-- http://localhost:5000/] [--orders N]`: puts a demo menu and staff into the Manhattan store of a **local** host, so the POS ([[src/Web/CoffeeShop.Pos/README|Pos]]) has something to sell. Uses the public API with a manager token from `POST /dev/token`, so it works only against a host in Development with the development issuer on (the AppHost does that). Fixed ids: running it twice is harmless.

| Data | |
|---|---|
| Coffee | Latte (S/M/L; Milk 0–1: whole, oat +0.75; Extras 0–3: extra shot +0.90, vanilla +0.60), Americano (S/M; Extras), Cold brew (M) |
| Food | Croissant, Bagel with cream cheese (station Food, allergens) |
| Staff (PIN) | Alex, Cashier (1234) · Sam, Barista (2345) · Morgan, Manager (9876) |

`--orders N` then places and pays N demo orders like the POS does (the demo register's device token, Alex's PIN, create, cash with the exact total into the register's drawer, opened with a $100 float when none is); it also registers the fake card reader `tmr_fake_counter` ("Counter reader") so the POS can take card payments, so the barista display `/kds` has tickets: `PosDemo.PlaceOrderAsync`.

`PosDemo.SeedAsync(HttpClient)`, `PosDemo.WaitUntilOrderableAsync` (polls a quote until Ordering's menu copy has the seed) and `PosDemo.PlaceOrderAsync` are also used by [[tests/E2E/README|tests/E2E]].
