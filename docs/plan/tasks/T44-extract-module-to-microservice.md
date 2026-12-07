# T44 · Extract a module into a microservice (playbook, on demand)

**Phase:** on demand (phase 7 or whenever a trigger below is hit) · **Estimate:** M per module (first one L, because the gateway and HTTP query clients are new)

## Goal
When there is a real reason, move one module out of `CoffeeShop.Host` into its own deployable service without changing its business code, its events or the URLs clients use. This task is a repeatable playbook; run it once per module that needs to move.

## Plan refs
§3.2 (module rules), §3.3 (extraction playbook), §5 (YARP gateway added at first extraction), §8.3 (schema → own database), §7 (consumer group per module).

## Depends on
MVP live. The module must pass all architecture tests (T05). For the first extraction: T15 route table.

## Triggers (any one)
- The module needs to scale differently from the rest (e.g. Ordering for online orders at peak, while the host is limited to 1 replica).
- A different release cadence or a separate team owns it.
- A fault in the module keeps affecting the shop (isolation).
- Different compliance scope (e.g. Payments if PCI scope grows).
- Multi-shop load (T42) shows one module dominates CPU or DB.

**Not a trigger:** "it would be cleaner". Each extraction adds a deployment, a database, monitoring and network calls.

## Design — steps

### Step 1: Split the deployment, same image (no code change)
- Deploy a second container app `ca-coffeeshop-<module>-<env>` from the `app-host` Bicep module (T11) with the **same host image**, `Modules:<Module>:Enabled=true` and all others `false`; internal ingress; its own managed identity with Event Hubs and Postgres rights.
- In the main host set `Modules:<Module>:Enabled=false`.
- The module's consumer group and outbox relay move with it: Kafka offsets are in the consumer group, outbox rows in its schema, so **no messages are lost or duplicated** (inbox covers any overlap).
- Order of switching: start the new app with the module enabled → stop the module in the main host (short overlap is safe because consumers share the group and the relay uses `SKIP LOCKED`).

### Step 2: Front with a gateway (first extraction only)
- Add `src/Gateway/CoffeeShop.Gateway` (YARP) with the route table from T15 (`docs/routes.md`): the extracted module's prefix → its app, everything else → main host. Front Door's origin becomes the gateway. SignalR hub routes with WebSockets.
- Token validation stays in each app (`CoffeeShop.Security`); the gateway forwards `Authorization`, `X-Staff-Token`, `X-Override-Token`.
- Clients do not change: same URLs.

### Step 3: Query interfaces over HTTP
- For each query interface the module exposes (e.g. `ICatalogQueries`), add internal endpoints in the module (`/internal/<module>/...`, managed-identity auth, internal ingress only) and an HTTP client implementation in its `.Contracts` (or a `.Client` project) registered by the host when `Modules:<Module>:Enabled=false` and `Modules:<Module>:BaseUrl` is set (hook prepared in T05). Use resilience handler + short cache where the data allows.

### Step 4: Own database
- Create database `<module>` (same server first; another server if load requires), role for the new identity.
- Copy the schema: stop writes briefly (scale the module app to 0 outside opening hours), `pg_dump --schema=<module> coffeeshop | psql <module>`, verify row counts, point the module's connection string to the new database, start the app, drop the old schema after a safety period (e.g. 7 days, after backup).
- Migrations job for the module only: `migrate --module <module>` against the new database.

### Step 5: Own project and pipeline (optional, later)
- Create `src/Services/<Module>/CoffeeShop.<Module>.Service` (thin `Program.cs` that adds ServiceDefaults, Security, Messaging and only this module) to drop unused code from the image.
- Pipeline path filter: `src/Modules/<Module>/**` → build and deploy this service; the main host image no longer includes the module (remove from `AddModules`).
- Publish the module's `.Contracts` as a versioned package if another repo needs it.

### Rollback at any step
Re-enable the module in the main host and disable it in the new app (step 1 and 3 are config only); step 4 is reversed by pointing back to the old schema while it still exists.

## Acceptance criteria (per extraction)
1. The module runs as its own container app; the main host no longer runs its endpoints, consumers or relay.
2. A full E2E run (T33 scenarios) passes before and after, with the same URLs from the POS.
3. No message lost or duplicated during the switch (compare outbox/inbox counts and business counts before/after; replay test).
4. Other modules' queries to the extracted module work over HTTP with p95 < 100 ms.
5. The module's data lives in its own database; the old schema is removed after the safety period.
6. Runbook `docs/runbooks/extract-module.md` updated with what was learned; ADR written for the extraction decision.

## Tests
Rehearse locally with Aspire first (and, if the budget allows, in a temporary Azure environment) with the walking-skeleton check from T13 (criterion 5) and the full E2E suite; load test the extracted module if scaling was the trigger.
