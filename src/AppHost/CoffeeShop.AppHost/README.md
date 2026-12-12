---
tags:
  - type/project
  - layer/hosting
aliases:
  - AppHost
  - Aspire AppHost
---

# CoffeeShop.AppHost

Aspire AppHost for **local development only** (never deployed). Part of [[src/README|src]].

`AppHost.cs` starts:

| Resource | What |
|---|---|
| `kafka` | Kafka container with Kafka UI and a data volume |
| `pg` / `coffeeshop` | Postgres container with pgAdmin and a data volume; database `coffeeshop` |
| `migrate` | [[src/Host/CoffeeShop.Host/README\|CoffeeShop.Host]] run with `migrate` (Loyalty on, so its schema is created), waits for the database; no launch profile, so it does not take the host's port 5000 |
| `host` | CoffeeShop.Host on http://localhost:5000 with `Kafka__CreateTopics=true`, `Security__DevelopmentIssuer__Enabled=true` (`POST /dev/token` stands in for Entra ID) `Psp__Provider=Fake` (card payments go through the fake PSP, which taps after 2 s and posts a signed webhook, T23), `Modules__Loyalty__Enabled=true` (T36; a customer signs in through `POST /dev/token` with the role `Customer`); allows the POS origin (`Api__AllowedOrigins__0`); waits for Kafka, Postgres and for `migrate` to complete; healthy when `/health` is (database, Kafka and Ordering's menu copy, T18) |
| `pos` | [[src/Web/CoffeeShop.Pos.Host/README\|POS static host]] on http://localhost:5126: the counter POS PWA in Development sign-in mode for the Manhattan store, API = `host` |
| `admin` | [[src/Web/CoffeeShop.Admin.Host/README\|Admin static host]] on http://localhost:5127: the back office in Development sign-in mode for the Manhattan store, API = `host` (its origin is added to the host's `Api:AllowedOrigins`) |

Run: `aspire run` or `dotnet run --project src/AppHost/CoffeeShop.AppHost` (needs Docker). Try the order → payment flow as described in the [[README|root README]]. Kafka and Postgres keep data in Docker volumes (`CoffeeShop:PersistData=false`, as the tests pass it, starts from empty containers); if consumers log `JoinGroup failed: Inconsistent group protocol` after a messaging change, stop the AppHost and remove the Kafka volume.

Try the POS: run `dotnet run --project tools/DevSeed` once ([[tools/DevSeed/README|DevSeed]]), open http://localhost:5126, sign in as Alex with PIN 1234. The barista display is http://localhost:5126/kds (`dotnet run --project tools/DevSeed -- --orders 4` puts paid demo orders on it). The back office is http://localhost:5127 (resource `admin`, T22): pick Manager or Owner on its sign-in screen; a saved change shows on an open POS within 2 s.

Tested by `CoffeeShop.AppHost.Tests` in [[tests/Integration/README|tests/Integration]] and `CoffeeShop.Pos.E2ETests` in [[tests/E2E/README|tests/E2E]] (need Docker).
