# Coffee Shop Platform: Task Index

This folder splits the [project plan](../README.md) (DRAFT v0.3, 7 Dec 2026) into **44 ordered tasks**. Each task has its own spec that a developer can implement from: goal, scope, dependencies, APIs, events, data model and acceptance criteria.

**Architecture (v0.3):** a **modular monolith**. One deployable (`CoffeeShop.Host`) with 7 modules (Catalog, Ordering, Payments, Barista, Inventory, Loyalty, Notifications). Each module owns a Postgres schema, talks to other modules only through Kafka events (D16) and `.Contracts` query interfaces, and can be moved into its own microservice with the [T44 playbook](T44-extract-module-to-microservice.md).

**Start here:** read [00-conventions.md](00-conventions.md) once (module rules, assumed decisions, definition of done), then the [event catalogue in T07](T07-event-contracts.md#event-catalogue), which every module task uses.

Estimates: **S** ≤ 2 days, **M** ≤ 1 week, **L** ≤ 2 weeks, for one developer.

---

## 1. Tasks in order

### Phase 0 · Discovery & decisions (weeks 1–2)
| # | Task | Depends on | Size |
|---|---|---|---|
| T01 | [Close open decisions and write ADRs](T01-decisions-and-adrs.md) | — | M |
| T02 | [Business and legal prerequisites (go-live blockers)](T02-business-legal-prerequisites.md) | — | calendar |
| T03 | [POS and KDS UX wireframes](T03-pos-kds-wireframes.md) | — | M |

### Phase 1 · Foundation (weeks 3–5)
| # | Task | Depends on | Size |
|---|---|---|---|
| T04 | [Repository baseline and conversion of the scaffold into a modular monolith](T04-repo-baseline.md) | T01 | M |
| T05 | [Modular host, module template, architecture tests, Aspire, ServiceDefaults](T05-modular-host-aspire-servicedefaults.md) | T04 | M–L |
| T06 | [Persistence building block](T06-persistence-building-block.md) | T04 | S–M |
| T07 | [Event contracts, envelope and topic catalogue](T07-event-contracts.md) | T04, T01 | M |
| T08 | [Kafka messaging building block (producer, consumer, retry, DLQ, auth)](T08-kafka-messaging.md) | T05, T07 | L |
| T09 | [Transactional outbox and idempotent inbox](T09-outbox-inbox.md) | T06, T08 | M |
| T10 | [CI pipeline (pull requests)](T10-ci-pipeline.md) | T04 | S–M |
| T11 | [Dev infrastructure in Azure (Bicep)](T11-dev-infrastructure-bicep.md) | T01, T02, T05, T07 | M–L |
| T12 | [Continuous deployment to Dev and migration job](T12-cd-dev-and-migrations.md) | T06, T10, T11 | M |
| T13 | [Walking skeleton in Azure (phase 1 exit)](T13-walking-skeleton.md) | T05, T07–T09, T11, T12 | S |

### Phase 2 · Core ordering (weeks 6–9)
| # | Task | Depends on | Size |
|---|---|---|---|
| T14 | [Staff identity, roles and POS PIN switch](T14-staff-identity-and-roles.md) | T02, T05, T06, T11 | M–L |
| T15 | [Host API surface: routing, auth, rate limits, SignalR, POS bootstrap](T15-host-api-surface.md) | T05, T14 | S–M |
| T16 | [Catalog module](T16-catalog-module.md) | T06, T07, T09, T14, T15 | L |
| T17 | [Store settings and sales tax configuration](T17-store-settings-and-tax-config.md) | T16, T02 (B2) | M |
| T18 | [Ordering module (lifecycle, pricing, NY sales tax)](T18-ordering-module.md) | T06, T07, T09, T14–T17 | L |
| T19 | [Barista / KDS module](T19-barista-kds-module.md) | T06, T07, T09, T14, T15 | M |
| T20 | [Counter POS PWA (online mode)](T20-pos-pwa.md) | T03, T14–T18 | L |
| T21 | [Barista display (KDS) UI](T21-kds-ui.md) | T19, T20 | M |
| T22 | [Back-office admin portal (MVP)](T22-back-office-admin-mvp.md) | T14–T17 | L |

### Phase 3 · Payments & receipts (weeks 10–12)
| # | Task | Depends on | Size |
|---|---|---|---|
| T23 | [Payments core and card payments (Stripe Terminal)](T23-payments-core-and-card.md) | T02 (B4), T06–T09, T14, T15, T17, T18 | L |
| T24 | [Cash payments, cash rounding and cash drawer](T24-cash-payments-and-drawer.md) | T23 | M |
| T25 | [Refunds and paid-order cancellations](T25-refunds-and-cancellations.md) | T23, T24, T14, T18 | M |
| T26 | [Receipts (print and email) with NY sales tax](T26-receipts.md) | T23, T24, T17 | M |
| T27 | [Day close (Z report), cash reconciliation, tips export](T27-day-close-z-report.md) | T23–T26 | M |
| T28 | [Quarterly NY sales tax report](T28-quarterly-sales-tax-report.md) | T27, T17 | S–M |

### Phase 4 · Inventory basic + hardening (weeks 13–14)
| # | Task | Depends on | Size |
|---|---|---|---|
| T29 | [Inventory module (basic)](T29-inventory-basic.md) | T16, T18 | M–L |
| T30 | [Offline-capable POS](T30-offline-pos.md) | T18, T20, T23, T24, T26 | L |
| T31 | [Observability, alerts and runbooks](T31-observability-alerts-runbooks.md) | T05, T08, T09, T11 | M |
| T32 | [Production environment and security hardening](T32-prod-environment-and-security.md) | T11, T12, T31 | L |
| T33 | [System test suites: E2E, UI, load, resilience](T33-test-suites-e2e-ui-load-resilience.md) | T13, T18–T30 | L |
| T34 | [Backups, restore test and data retention](T34-backup-restore-and-retention.md) | T11, T26, T32 | S–M |

### Phase 5 · Pilot & go-live (weeks 15–16)
| # | Task | Depends on | Size |
|---|---|---|---|
| T35 | [Pilot, staff training and go-live](T35-pilot-and-go-live.md) | T01–T34, T02 (B1) | 2 weeks |

### Phase 6 · Phase 2 features (+6–10 weeks)
| # | Task | Depends on | Size |
|---|---|---|---|
| T36 | [Customer identity and Loyalty module](T36-customer-identity-and-loyalty.md) | MVP, T18, T25 | L |
| T37 | [Online pre-order and pay (customer PWA)](T37-online-ordering-customer-pwa.md) | T36, T18, T19, T23 | L |
| T38 | [Notifications module](T38-notifications-module.md) | T36, T26, T29 | M |
| T39 | [Sales analytics (Capture → Power BI / Fabric)](T39-analytics.md) | T11, T07 | M |
| T40 | [Azure Managed Redis](T40-managed-redis.md) | T16, T18, T19 | S–M |
| T41 | [Full inventory: suppliers, POs, counts, costs](T41-full-inventory-and-suppliers.md) | T29, T38 | L |

### Phase 7 · Phase 3 features (later)
| # | Task | Depends on | Size |
|---|---|---|---|
| T42 | [Multi-shop management](T42-multi-shop.md) | phase 2 | L |
| T43 | [Delivery platform integrations](T43-delivery-platforms.md) | T18, T16, T19, T37 | L |

### On demand · Move a module out
| # | Task | Depends on | Size |
|---|---|---|---|
| T44 | [Extract a module into a microservice (playbook)](T44-extract-module-to-microservice.md) | MVP live, a trigger from the spec | M per module |

**Not built (buy instead):** payroll, staff scheduling and time tracking (§4.2, §10.1) — choose a SaaS in T02 (B7); T27 exports tips in its import format. Native mobile apps: phase 3 at the earliest.

---

## 2. Dependency graph (MVP)

```mermaid
flowchart LR
  T01 --> T04 --> T05 & T06 & T07 & T10
  T05 & T07 --> T08
  T06 & T08 --> T09
  T05 & T07 --> T11
  T06 & T10 & T11 --> T12
  T09 & T12 --> T13
  T13 -. after go-live, when needed .-> T44
  T11 --> T14 --> T15
  T09 & T15 --> T16 --> T17 --> T18
  T09 & T15 --> T19
  T03 & T18 --> T20
  T19 & T20 --> T21
  T17 --> T22
  T02 & T18 --> T23 --> T24 --> T25
  T24 --> T26 --> T27 --> T28
  T16 & T18 --> T29
  T20 & T24 & T26 --> T30
  T11 --> T31 --> T32
  T30 & T29 & T28 --> T33
  T32 --> T34
  T33 & T34 --> T35
```

**Parallel tracks for 2–3 developers:** after T05 (module template) and T09, one developer takes the Catalog → Ordering modules (T16–T18), one takes the Barista module + UIs (T19–T21), one takes infra and CD (T11–T12, later T31–T32). Separate modules keep merge conflicts low even in one deployable. In phase 3 one developer owns Payments (T23–T28) while another does Admin (T22) and Inventory (T29).

**Critical path:** T02 (PSP onboarding, Certificate of Authority, hardware) → T23 → T30 → T35. Start T02 on day 1.

---

## 3. Every step of the plan, mapped to tasks

| Plan section | Step / requirement | Task(s) |
|---|---|---|
| §1 Executive summary | .NET 10, Aspire, ACA, Event Hubs Kafka, Postgres, Entra, PSP + cash, Bicep + GitHub Actions OIDC, OpenTelemetry | T04, T05, T08, T11, T12, T14, T23, T24, T31 |
| §2 Assumptions A1–A10 | validate each assumption | T01 |
| §3 Modular monolith (D1, D16) | module rules, architecture tests, schema per module, events between modules | T04, T05, T06, T07, T08, T09 |
| | extraction playbook | T44 |
| §4.2 Features (MVP) | menu with modifiers | T16 |
| | counter POS | T20 |
| | KDS real-time | T19, T21 |
| | card and cash payment | T23, T24 |
| | receipts with NY tax, 3+ (7) years | T26, T34 |
| | Z report, drawer reconciliation, quarterly tax export | T27, T28 |
| | staff login and roles | T14 |
| | basic ingredient inventory | T29 |
| §4.2 Features (phase 2) | online pre-order | T37 |
| | loyalty | T36 |
| | full inventory, low stock, POs | T41 |
| | notifications | T38 |
| | analytics dashboard | T39 |
| §4.2 Features (phase 3) | multi-shop | T42 |
| | delivery integrations | T43 |
| | staff scheduling (buy) | T02 (B7) |
| §4.3 Key flows | counter happy path | T18, T19, T23, T33 (E2E) |
| | failure handling (decline, out of stock) | T18, T16, T29 |
| | offline counter | T30 |
| §5 Architecture | one host, Front Door in front, YARP only at first extraction | T05, T15, T32, T44 |
| | events for state changes between modules, schema ownership, local menu copy | T07, T09, T18 |
| | outbox / inbox | T09 |
| | choreography, Ordering owns order state | T18 |
| | SignalR real-time | T18, T19, T40 |
| §6 Module catalogue | Catalog / Ordering / Payments / Barista / Inventory / Loyalty / Notifications / Host | T16 / T18 / T23–T28 / T19 / T29, T41 / T36 / T38 / T05, T15 |
| | front-end apps (POS, KDS, customer, back-office) | T20, T21, T37, T22 |
| | module template (Minimal APIs, `.Contracts`, EF Core per schema, migration job, ServiceDefaults) | T05, T06, T12 |
| §7.1 Broker choice (D4), local Kafka, managed identity auth | | T01, T05, T08, T11 |
| §7.2 Topic design | | T07, T11 |
| §7.3 Event contracts (CloudEvents, JSON, versioning, D5) | | T07 |
| §7.4 Reliability patterns, library (D6) | | T08, T09 |
| §7.5 KEDA autoscaling | | T11, T32 |
| §8.1–8.3 Database selection (D7, D8), schema per module, PgBouncer, Redis, Blob | | T01, T06, T11, T40 |
| §8.4 Data rules | | T06, 00-conventions |
| §9.1 Resource list | | T11 (Dev), T32 (Prod) |
| §9.2 Networking, shop network | | T11, T32, T02 (B6) |
| §9.3 IaC (D9) | | T11 |
| §9.4 Region (D12) | | T01, T11 |
| §10 Security | staff identity | T14 |
| | customer identity | T36 |
| | module-to-module, secrets | T05, T08, T11, T12, T14 |
| | PCI DSS | T23, T32 |
| | personal data, SHIELD Act, no biometrics | T36, T31, T32 |
| | OWASP, scanning | T10, T15, T32 |
| | audit | T14, T29 |
| §10.1 Sales tax | rate per store, TaxCategory, dine-in/to-go, combos, tips not taxed, rounding, records, ST-100, Certificate of Authority (D14) | T17, T18, T26, T28, T02 |
| §10.1 Cash | first-class cash, offline cash, no higher cash price, max bill, round down to nickel | T24, T30 |
| §10.1 Surcharges (D15) | none; dual pricing only if chosen | T01, T16, T20 |
| §10.1 Tips and pay | record and report tips per staff; no split logic; buy payroll | T23, T24, T27, T02 (B3, B7) |
| §10.1 Other NYC | delivery fees/commissions, calories/allergens fields, WCAG 2.2 AA | T43, T16, T37 |
| §10.1 PSP choice (D10) | | T01, T02 (B4), T23 |
| §11 Observability | OpenTelemetry, dashboards, alerts, health, runbooks, backups, cost | T05, T31, T34 |
| §12 Repository layout and standards | | T04, T10 |
| §13 Testing strategy | architecture, unit, integration, E2E, contract, UI, load, chaos, pilot | each task + T05, T07, T33, T35 |
| §14 CI/CD and environments | PR pipeline, one image main → Dev, release → Prod, migration job, rollback | T10, T12, T32 |
| §15 Roadmap | phases 0–7, extraction when needed | phases in section 1 above, T44 |
| §16 Cost estimate | budgets, caps, verify in calculator | T11, T31, T32 |
| §17 Decisions D1–D16 (D1, D16 decided) | | T01 |
| §18 Risk register R1–R11 | mitigations | R1: T05 (architecture tests), T04–T09 · R1b: T12 (rollback), T31, T44 · R2: T17, T28 · R2b: T24, T30 · R3: T30, T02 · R4: T09, T33 · R5: T09 · R6: T31 · R7: T02, T23 (Fake PSP) · R8: T32 · R9: T34 · R10: T01, T31 · R11: T07 |
| §19 ADR backlog (ADR-001 … ADR-014) | | T01 (+ ADR-015, ADR-016 for spec choices) |

---

## 4. Phase exit criteria (from §15)

| Phase | Exit criterion | Proven in |
|---|---|---|
| 0 | All [DECIDE] items closed | T01 |
| 1 | Trace visible across 2 modules, through Kafka, in App Insights | T13 |
| 2 | Order placed on POS appears on KDS in < 2 s | T19, T20, T21 |
| 3 | Card and cash sales reconcile with PSP report; accountant signs off tax report | T27, T28 |
| 4 | Load test passes, restore test done, security checklist done | T33, T34, T32 |
| 5 | One full week of real sales without data loss | T35 |

---

## 5. Decision impact
<a id="decision-impact"></a>
D1 (modular monolith) and D16 (Kafka between modules from day one) are decided. Specs assume the recommended answer for every other decision. If T01 lands differently, update these tasks:

| Decision | If the answer differs | Tasks to revise |
|---|---|---|
| D2 online ordering in MVP | move T36, T37 (and T38 order-ready) into phases 2–3; MVP +~4 weeks | T36, T37, T38, T15, T23 |
| D3 React/TypeScript | rewrite UI tech sections; shared `OrderCalculator` for offline must be ported to TS or compiled to WASM | T20, T21, T22, T30, T37 |
| D4/D5 Confluent Cloud + Protobuf/Avro | Schema Registry, API-key auth, no topic-count limit | T07, T08, T11 |
| D6 Wolverine | replace own wrapper/outbox with Wolverine's Kafka transport and Postgres outbox | T08, T09 |
| D7 HA at launch | Postgres zone-redundant HA, ~2× DB cost | T11, T32 |
| D8 Azure SQL | SQL Server provider (schemas still per module), Testcontainers MsSql, different outbox locking | T04, T06, T09, T11 |
| D9 Terraform | IaC sections | T11, T12, T31, T32 |
| D10 Adyen / Square | new `IPaymentProvider` implementation; webhook and terminal flows | T23, T25, T27, T30 |
| D14 buy tax engine | `OrderCalculator` calls the tax API; offline tax needs cached rates | T17, T18, T30 |
| D15 dual pricing | `cash_price` in Catalog and events, POS/menu show both prices | T16, T18, T20, T24, T26 |

---

## 6. Spec choices to confirm

Where the plan left a gap, the specs pick one answer (marked **(spec choice)** in the files). Review these in T01:

1. Store settings and staff PIN profiles live in the **Catalog** module (no new module) — T14, T17, ADR-015.
2. Z report, tips export and quarterly tax report are produced by **Payments**, using the tax breakdown carried in `OrderCreated` — T27, T28, ADR-016.
3. A declined card leaves the order **Pending** so the cashier can retry or take cash (plan §4.3 says Cancelled; nothing reaches the KDS either way) — T18.
4. Ordering completes the order when the barista marks it **Ready** (`OrderReady` → `OrderCompleted`) — T18.
5. Payments also consumes `catalog.menu-events.v1` for `StoreSettingsChanged` — T07, T23.
6. Device-local PIN verifier to allow staff switching offline — T30.
7. Offline orders keep client prices when the menu changed in between — T30.
8. Email receipts sent by Payments through ACS in MVP (address never stored), moved to Notifications in phase 2 — T26, T38.
9. Loyalty points on net sales before tax; 24-month inactivity deletion — T36.
10. No new Kafka topics after MVP (9 of 10 event hubs used on Event Hubs Standard) — T07, T41, T43.
11. Shared event types (`OrderLine`, enums) live in `CoffeeShop.Ordering.Contracts`; the host maps the PSP webhook and the POS bootstrap — T07, T15.
12. Host runs 1 replica in MVP (SignalR without backplane); scale-out needs T40 or an extraction (T44) — T11, T32, T40.

---

## 7. Existing code

`coffee-shop/coffee-shop.bundle` holds a first scaffold (one commit, `28a5df9`) built as separate microservices with a YARP gateway. It predates the plan's decisions (Azure SQL + Cosmos, topic per event, no outbox, no Aspire, no modules). **T04** converts it into the modular monolith and lists what to keep; T07–T09, T11 and T12 replace the rest.
