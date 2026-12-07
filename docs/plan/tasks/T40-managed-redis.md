# T40 · Azure Managed Redis (cache, rate limits, SignalR backplane)

**Phase:** 6 · **Estimate:** S–M

## Goal
Allow the host (and later extracted services) with real-time hubs and hot reads to scale beyond one replica by adding a shared cache and SignalR backplane on **Azure Managed Redis** (not the retiring Azure Cache for Redis).

## Plan refs
§1 (cache phase 2), §8.3 (Managed Redis uses; do not start on Azure Cache for Redis — retirement), §5 ([DECIDE] Azure SignalR Service when scaling out), §16.

## Depends on
T16, T18, T19, T15, T11.

## Scope
**In:** Bicep module (smallest Managed Redis SKU, Entra auth); Aspire `AddRedis` locally; `HybridCache` for Catalog menu (`Microsoft.Extensions.Caching.Hybrid` with Redis L2); distributed rate limiting in the host; SignalR Redis backplane for the Ordering and Barista hubs so the host can run 2+ replicas **or** Azure SignalR Service (decide with cost comparison: ADR).
**Out:** using Redis as a primary store for tickets (§8.1 option; not planned).

## Acceptance criteria
1. The host runs with 2 replicas; KDS and POS receive every hub message regardless of replica.
2. Menu cache invalidates across replicas within 2 s of a change.
3. Host rate limits are enforced across replicas.
4. Redis outage degrades gracefully (cache miss → DB; hubs fall back to single replica behaviour documented in runbook).
