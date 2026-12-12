# Decision log

All open questions of the [project plan](plan/README.md) were closed on **7 December 2026** by the owner (Aleksandr). ADRs in `docs/adr/` (task T01) expand the architectural ones.

## Decisions (plan §17)

| ID | Decision | Answer | Date | Why |
|---|---|---|---|---|
| D1 | Architecture style | **Modular monolith first**, microservice-ready modules | 2026-12-07 | One shop, one developer: one deployable is far cheaper to build and run; module rules keep a later split cheap (plan §3, task T44). |
| D2 | MVP scope | **Counter only** + manual sold-out marking. Phase 2: online ordering, loyalty, notifications, inventory, offline POS | 2026-12-07 | Fastest path to first sales for a solo developer. |
| D3 | Front-end tech | **Blazor WebAssembly** | 2026-12-07 | One language and stack (.NET 10). |
| D4 | Kafka broker | **Azure Event Hubs Standard** (Kafka endpoint) | 2026-12-07 | Managed, managed-identity auth, ~$22/month. |
| D5 | Event format | **JSON** with per-module `.Contracts` projects and schema compatibility tests | 2026-12-07 | Simple; Azure Schema Registry adds little at our scale. |
| D6 | Messaging library | **Own thin wrapper over Confluent.Kafka** + own outbox/inbox | 2026-12-07 | Full control, no licence risk. |
| D7 | DB high availability | **None at launch**; revisit with shop #2 | 2026-12-07 | Cost; point-in-time restore covers data loss. |
| D8 | Database engine | **PostgreSQL Flexible Server**, one database, schema per module | 2026-12-07 | ACID, cheap Burstable tier, portable. |
| D9 | Infrastructure as code | **Bicep** | 2026-12-07 | Native Aspire/azd path, Azure only. |
| D10 | Payment provider | **Stripe Terminal + Stripe Payments** | 2026-12-07 | Best API and .NET SDK, on-reader tipping. Can switch via `IPaymentProvider` if another provider offers a much better rate. |
| D11 | Location | **Manhattan, New York City** | 2026-12-06 | — |
| D12 | Azure region | **East US 2** | 2026-12-07 | Close to NYC, all services available. |
| D13 | Team and budget | **One developer (the owner) with AI coding assistants; small-business start; Azure under $100/month** (estimate $65–$80) | 2026-12-07 | Drives scope cuts, timeline (22–26 weeks to first sale) and the one-environment Azure setup (plan §15, §16). |
| D14 | Sales tax engine | **Build** our rule table, reviewed by an NY accountant | 2026-12-07 | One jurisdiction, few categories. Revisit outside NYC. |
| D15 | Card surcharge | **None** | 2026-12-07 | Simplest and NY-law safe. |
| D16 | Event transport inside the monolith | **Kafka (Event Hubs) from day one** | 2026-12-07 | Keeps the Kafka goal; extracting a module is a deployment change. |

## Assumptions (plan §2)

A1–A10 confirmed on 2026-12-07. A6 answered with a 4G/5G backup router and a paper cash fallback at launch (offline POS in phase 2). A7 answered by D13.

## Scope and cost choices (2026-12-07)

| Choice | Detail |
|---|---|
| Inventory (T29) moved to phase 2 | Staff mark items sold out by hand until then. |
| Offline POS (T30) moved to phase 2 | 4G backup router + paper cash slips entered later by a manager (T24, T31 runbook). Cash stays accepted during outages (NYC / NY State law). |
| Light load and resilience testing | 300 orders/hour with a 600/hour burst; host-kill, Kafka-outage and PSP-failure scenarios only (T33). |
| One Azure environment | No dev/staging in Azure; development is local with Aspire; releases are smoke-tested on a new revision before taking traffic (T11, T12). |
| No Front Door at launch | No WAF/CDN; Container Apps ingress with custom domain and managed certificate; host rate limits (T32). |
| Host scales to zero at night | Warmed 30 min before opening; PWAs served by the host. |
| Postgres B1ms | Upgrade to B2s if the load test needs it. |

## Design choices confirmed (task index §6)

1. Store settings and staff PIN profiles live in the Catalog module (ADR-015).
2. Payments produces the Z report, tips export and quarterly sales tax report (ADR-016).
3. A declined card leaves the order Pending (retry or cash).
4. An order is Completed when the barista marks it Ready.
5. Payments consumes `catalog.menu-events.v1` for `StoreSettingsChanged`.
6. Device-local PIN verifier for offline staff switching (phase 2, with T30).
7. Offline orders keep client prices when the menu changed in between (phase 2, with T30).
8. Payments emails receipts in MVP; moved to Notifications in phase 2.
9. Loyalty points on net sales before tax; inactive customer data deleted after 24 months. Confirmed by the owner on 2026-12-12 together with: points never expire at launch; all three stay configurable (`Modules:Loyalty`).
10. No new Kafka topics after MVP (9 of 10 event hubs on Event Hubs Standard).
11. Shared order types (`OrderLine`, enums) live in `CoffeeShop.Ordering.Contracts`; the host maps the PSP webhook and POS bootstrap.
12. Host runs one replica in MVP; scale-out needs T40 (Redis backplane) or T44 (extraction).
