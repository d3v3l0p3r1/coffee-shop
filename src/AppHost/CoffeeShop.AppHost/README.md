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
| `pg` / `coffeeshop` | Postgres container with pgAdmin; database `coffeeshop` |
| `migrate` | [[src/Host/CoffeeShop.Host/README\|CoffeeShop.Host]] run with `migrate`, waits for the database |
| `host` | CoffeeShop.Host with `Kafka__CreateTopics=true` and `Security__DevelopmentIssuer__Enabled=true` (`POST /dev/token` stands in for Entra ID); waits for Kafka, Postgres and for `migrate` to complete; healthy when `/health` is (database, Kafka and Ordering's menu copy, T18) |

Run: `aspire run` or `dotnet run --project src/AppHost/CoffeeShop.AppHost` (needs Docker). Try the order → payment flow as described in the [[README|root README]]. Kafka and Postgres keep data in Docker volumes; if consumers log `JoinGroup failed: Inconsistent group protocol` after a messaging change, stop the AppHost and remove the Kafka volume. POS and admin PWAs join here in T20/T22.

Tested by `CoffeeShop.AppHost.Tests` in [[tests/Integration/README|tests/Integration]] (needs Docker).
