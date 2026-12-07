# T13 · Walking skeleton in Azure (phase 1 exit)

**Phase:** 1 exit · **Estimate:** S

## Goal
Prove the whole foundation end to end in Azure: one HTTP request through the host creates data in one module, an event goes through that module's outbox to Event Hubs (managed identity), a second module in the same host consumes it through its own consumer group and inbox, and one trace shows all hops in Application Insights.

## Plan refs
§15 phase 1 exit criteria ("Trace visible across 2 modules, through Kafka, in App Insights").

## Depends on
T05, T07, T08, T09, T11, T12. Auth can be off for this test (before go-live only) behind a feature flag (removed when T14 lands).

## Scope
**In:** a minimal real slice: `POST /api/ordering/orders` stub that stores an `Order` row and publishes `OrderCreated`; Payments consumes `OrderCreated` and stores an `expected_payments` row. Both are the first real migrations of those modules (schemas `ordering` and `payments`) (to be extended in T18/T23).
**Out:** business rules.

## Acceptance criteria
1. Calling the endpoint in Azure returns 201; within 2 s Payments has the row.
2. Application Insights transaction search shows one end-to-end trace: host HTTP (ordering module, DB) → ordering outbox relay → Event Hubs → payments module consumer (DB), all spans tagged with their module.
3. Sending the same event twice (replay tool or manual) creates one Payments row.
4. Stopping the host (scale to 0) after the order is written and starting it again: the event is still delivered and consumed once.
5. Running the same image a second time with only `Modules:Payments:Enabled=true` (and Payments disabled in the first app) still completes the flow: proves the extraction path (T44) early.
6. Demo recorded and linked; the phase 1 exit criterion is checked off in the plan.

## Tests
`tests/Integration` Aspire test of the same flow locally (kept as the first E2E test, extended in T33).
