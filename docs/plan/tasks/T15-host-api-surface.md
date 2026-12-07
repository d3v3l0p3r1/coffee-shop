# T15 · Host API surface: routing, auth, rate limits, CORS, SignalR, POS bootstrap

**Phase:** 2 · **Estimate:** S–M

## Goal
`CoffeeShop.Host` is the single public API: module endpoints are grouped under stable URLs, tokens are validated once, rate limits and CORS protect it, SignalR hubs work through Front Door, and the POS gets one bootstrap call. URLs are chosen so that, when a module is extracted, a YARP gateway can serve the same paths with no client change (T44).

## Plan refs
§5 (no gateway and no Front Door at start; Container Apps ingress → host; YARP added at first extraction), §6 host row, §10 (OWASP: rate limiting).

## Depends on
T05, T14. Custom domain and TLS come in T11/T32.

## Scope
**In:** route conventions; authentication/authorization wiring; rate limiting; CORS; header hygiene; request limits; hub mapping; PSP webhook route; POS bootstrap endpoint; per-module OpenAPI.
**Out:** WAF, TLS custom domain, caching (T32); YARP gateway (T44, only when needed).

## Design

### Route conventions
| Path | Owner | Notes |
|---|---|---|
| `/api/catalog/**` | Catalog module | `app.MapGroup("/api/catalog")` inside `CatalogModule.Map` |
| `/api/ordering/**` | Ordering | |
| `/api/payments/**` | Payments | long-running terminal calls: request timeout 100 s on `/api/payments/terminal-payments*` |
| `/api/barista/**` | Barista | |
| `/api/inventory/**` | Inventory | |
| `/api/loyalty/**` | Loyalty (phase 2) | |
| `/webhooks/psp/**` | Payments | **anonymous**, no CORS, body ≤ 1 MB, signature checked by Payments (T23) |
| `/hubs/orders` | Ordering | SignalR (WebSockets) |
| `/hubs/kds` | Barista | SignalR (WebSockets) |
| `/bff/pos/bootstrap` | host (composition) | see below |
| `/health`, `/alive` | host | |

A module maps routes only under its own prefix (checked by a startup assertion and a test that lists all endpoints).

### Security
- `AddCoffeeShopAuthentication()` (T14) in the host; **default policy requires an authenticated user**; endpoints opt into roles. Anonymous: PSP webhooks, health, (phase 2) `GET /api/catalog/menu` for the customer app.
- Rate limiting (`Microsoft.AspNetCore.RateLimiting`): per device/user 600 req/min; `/api/catalog/staff/pin-sessions` 10 req/min per device; per IP 120 req/min for anonymous routes. 429 with `Retry-After`.
- CORS: only configured PWA origins (`pos`, `admin`, `customer`).
- Body limit 256 KB except image upload (5 MB).
- Strip any incoming `X-Internal-*` headers; honour `X-Forwarded-*` only from the Container Apps ingress (`ForwardedHeadersOptions.KnownNetworks` = ACA environment); serve the PWAs' static files with cache headers.
- Security headers: `X-Content-Type-Options`, `Referrer-Policy`, no `Server` header.

### POS bootstrap
`GET /bff/pos/bootstrap` (role Device): the host calls `ICatalogQueries.GetMenuAsync`, `GetCurrentStoreAsync` and `GetStaffRosterAsync` (Catalog `.Contracts`) and returns `{ menu, store, roster, serverTime }`, ETag from combined versions, 304 when unchanged. After an extraction of Catalog the same interface is served by HTTP (T44); the endpoint does not change.

### OpenAPI
One document per module (`/openapi/catalog.json`, …) in Development; clients (T20, T22) generate typed clients per module.

## Acceptance criteria
1. Every module's endpoints are reachable under its prefix; no module registers routes outside it (test).
2. Unauthenticated calls to protected routes get 401; PSP webhook works anonymously.
3. Rate limits return 429 with `Retry-After`.
4. SignalR hubs work over WebSockets (KDS receives pushes).
5. Bootstrap returns all three parts in < 300 ms (p95) in Azure, 304 on repeat.
6. A route table (`docs/routes.md`) lists every prefix and its module, ready for a YARP config in T44.

## Tests
Integration tests with `WebApplicationFactory<Program>`: routing, auth, CORS, rate limit, header stripping, endpoint-prefix rule.
