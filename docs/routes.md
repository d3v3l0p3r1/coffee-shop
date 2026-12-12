---
tags:
  - type/docs
  - status/final
  - phase/mvp
aliases:
  - Route table
---

# Route table

Every public path of `CoffeeShop.Host` and who owns it (task [[docs/plan/tasks/T15-host-api-surface|T15]]). When a module is extracted (T44), a YARP gateway serves the same paths, so clients never change: each prefix below becomes one YARP route to the module's service. `ApiSurfaceTests.Every_route_belongs_to_its_module_prefix_or_to_the_host` fails when a route falls outside this table, and the host refuses to start when a module maps a route outside its own prefixes (`MapModules`, [[src/BuildingBlocks/CoffeeShop.Modularity/README|Modularity]]).

| Prefix | Owner | Access | Notes |
|---|---|---|---|
| `/api/catalog/**` | [[src/Modules/Catalog/README\|Catalog]] | signed in; roles per endpoint | `/api/catalog/.well-known/staff-jwks.json` and `/api/catalog/images/**` (menu images, cached a year) anonymous; `POST /api/catalog/admin/items/{id}/image` 5 MB body; `/api/catalog/staff/pin-sessions` 10 per minute per device |
| `/api/ordering/**` | [[src/Modules/Ordering/README\|Ordering]] | signed in | |
| `/hubs/orders` | Ordering | signed in | SignalR (T18). Tokens may come as `access_token` / `staff_token` query parameters on `/hubs/*` only |
| `/api/payments/**` | [[src/Modules/Payments/README\|Payments]] | signed in | T23 adds a 100 s timeout on `/api/payments/terminal-payments*` |
| `/webhooks/psp/**` | Payments | **anonymous**, no CORS, body ≤ 1 MB | signature checked by Payments (T23); answers 501 until then |
| `/api/barista/**` | [[src/Modules/Barista/README\|Barista]] | signed in | |
| `/hubs/kds` | Barista | signed in | SignalR (T19) |
| `/api/inventory/**` | [[src/Modules/Inventory/README\|Inventory]] | signed in | |
| `/api/loyalty/**` | [[src/Modules/Loyalty/README\|Loyalty]] | signed in: customers (`/me`, rewards), cashiers (lookup, redeem), managers (`/admin/rewards`) | phase 2, off by default; customer tokens from Entra External ID (T36) |
| `/api/notifications/**` | [[src/Modules/Notifications/README\|Notifications]] | signed in | phase 2, off by default |
| `/api/<module>/_ping` | each enabled module | anonymous | deployment smoke test (T12) |
| `/bff/pos/bootstrap` | host (composition) | role Device | menu, store, roster, server time from `ICatalogQueries`; ETag, 304 when unchanged |
| `/health`, `/alive` | host | anonymous | probes; never rate limited |
| `/openapi/<module>.json`, `/openapi/host.json` | host | anonymous | Development only |
| `/dev/token` | host | anonymous | Development only, with `Security:DevelopmentIssuer:Enabled=true` |

Everything else answers 401 without a token and 404 with one.

**Limits for every route:** 600 requests per minute per signed-in account, 120 per minute per IP for anonymous calls (429 with `Retry-After`); request bodies up to 256 KB unless an endpoint allows more (`[RequestSizeLimit]`: images 5 MB, webhooks 1 MB); CORS only for the origins in `Api:AllowedOrigins`. Details in [[src/Host/CoffeeShop.Host/README|Host]].

## YARP after an extraction (T44)

```json
{ "Routes": { "catalog": { "ClusterId": "catalog", "Match": { "Path": "/api/catalog/{**rest}" } } },
  "Clusters": { "catalog": { "Destinations": { "d1": { "Address": "https://catalog.internal/" } } } } }
```

Repeat per extracted module and its extra prefixes (`/hubs/...`, `/webhooks/psp/...`); every other path keeps going to the host.
