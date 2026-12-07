# Coffee Shop Platform: Project Plan

> **Status:** DRAFT v0.3 for validation, 7 December 2026 (v0.3: **modular monolith first**, built so each module can later become a microservice; see section 3. v0.2: location set to Manhattan, New York City; see section 10.1)
> **Stack:** .NET 10 (LTS), Azure, modular monolith (microservice-ready modules), Apache Kafka protocol
> **How to use this document:** read sections 1 to 3 first. Every decision that still needs your sign-off is marked **[DECIDE]** and collected in section 17. Prices are estimates and must be checked in the [Azure pricing calculator](https://azure.microsoft.com/pricing/calculator/) before any purchase.

---

## Table of contents

1. [Executive summary](#1-executive-summary)
2. [Assumptions to validate](#2-assumptions-to-validate)
3. [Architecture style: modular monolith first, microservices later](#3-architecture-style-modular-monolith-first-microservices-later)
4. [Business scope and features](#4-business-scope-and-features)
5. [Architecture overview](#5-architecture-overview)
6. [Module catalogue](#6-module-catalogue)
7. [Messaging with Kafka](#7-messaging-with-kafka)
8. [Database selection](#8-database-selection)
9. [Azure infrastructure](#9-azure-infrastructure)
10. [Security, identity and compliance](#10-security-identity-and-compliance)
11. [Observability and operations](#11-observability-and-operations)
12. [Repository layout and engineering standards](#12-repository-layout-and-engineering-standards)
13. [Testing strategy](#13-testing-strategy)
14. [CI/CD and environments](#14-cicd-and-environments)
15. [Roadmap and milestones](#15-roadmap-and-milestones)
16. [Cost estimate](#16-cost-estimate)
17. [Decisions needed from you](#17-decisions-needed-from-you)
18. [Risk register](#18-risk-register)
19. [Architecture decision records (ADR) backlog](#19-architecture-decision-records-adr-backlog)
20. [Sources](#20-sources)

---

## 1. Executive summary

We build a cloud platform for a new coffee shop that covers counter sales (POS), online pre-orders, the barista screen, payments, menu, stock and loyalty. It starts as **one deployable application made of strictly separated modules** (a modular monolith). Each module owns its data and talks to other modules only through events and published contracts, so any module can be moved out into its own microservice later without a rewrite. The design is ready to grow from one shop to a small chain.

**Recommended stack in one table**

| Concern | Recommendation | Why |
|---|---|---|
| Architecture | **Modular monolith**: one ASP.NET Core host, 7 business modules, schema per module, events between modules | Far less to build, deploy and run than 7 services, while keeping the boundaries that make a later split cheap. See section 3. |
| Runtime | **.NET 10 LTS** (C# 14) | Supported until **14 Nov 2028**. .NET 11 (Nov 2026) is STS, so it is not a good base for a new product. |
| Local orchestration | **Aspire** (AppHost + ServiceDefaults) | One command runs the application, Kafka, Postgres and the dashboard locally. It also generates Azure deployment. |
| Hosting | **Azure Container Apps** (ACA): one app for the monolith, plus static hosting for the web apps | Serverless containers, no Kubernetes cluster to operate. Extracted modules later become extra container apps in the same environment. |
| Messaging between modules | **Outbox + Kafka** (Azure Event Hubs, Kafka endpoint, Standard tier); Kafka from day one (✅ D16); **[DECIDE] D4** vs Confluent Cloud | Modules already talk as if they were separate services, so moving one out changes deployment, not code. Real Kafka client (`Confluent.Kafka`), very low cost at our volume. |
| Main database | **Azure Database for PostgreSQL – Flexible Server**, one server, one database, **one schema per module** | Relational data (orders, payments, stock) needs ACID. No cross-schema joins or foreign keys, so a schema can move to its own database when its module is extracted. |
| Cache | **Azure Managed Redis** (optional, phase 2) | Azure Cache for Redis is being retired. Not needed for MVP. |
| Analytics | Event Hubs Capture to Data Lake, later Microsoft Fabric / Power BI | Sales reports without touching operational DBs. |
| Identity | Microsoft Entra ID (staff), Entra External ID (customers) | Managed, no passwords stored by us. |
| Payments | External PSP with card terminals (Stripe recommended, Adyen / Square alternatives) **[DECIDE]**, plus **cash (required by NYC and NY State law)** | Keeps us out of most PCI DSS scope; NY rules in section 10.1. |
| IaC + CI/CD | Bicep via `azd` / Aspire, GitHub Actions with OIDC | No stored cloud secrets in GitHub. |
| Observability | OpenTelemetry to Azure Monitor / Application Insights | Built into Aspire ServiceDefaults. |

**MVP timeline:** about **14 to 16 weeks** (the modular monolith saves 1 to 2 weeks of infrastructure work, kept as buffer) for a small team (2 to 3 developers) to reach "first coffee sold through the system", followed by hardening. See section 15.

**Estimated Azure cost:** roughly **$130–$300 / month** for production MVP plus about **$35–$70 / month** for a dev environment. See section 16.

---

## 2. Assumptions to validate

Please confirm or correct each line. Several decisions change if these are wrong.

| # | Assumption | If wrong, what changes |
|---|---|---|
| A1 | One shop at launch, 2 to 5 shops within 2 years | More shops: add `storeId` everywhere (already planned), consider Premium tiers earlier. |
| A2 | Peak load is about 100 to 300 orders per hour per shop | Much higher: bigger DB tier, more partitions. |
| A3 | Customers order at the counter **and** online (web / mobile PWA) for pickup | Counter only: drop customer app and External ID from MVP, saves ~4 weeks. |
| A4 | Card payments go through a third-party PSP with physical terminals. We never see card numbers. | If we must integrate a local bank terminal: extra adapter work. |
| A5 | ✅ **Confirmed: Manhattan, New York City.** The US has no fiscal printer / online cash register rules. What applies instead: NY sales tax, NYC and NY State cash acceptance laws, NY card surcharge rules, NY wage and tip rules. | See section 10.1. |
| A6 | Internet at the shop can fail. The counter must keep selling. | If you accept "no internet, no sales", POS becomes much simpler. |
| A7 | Development team: 2 to 3 .NET developers, one of them comfortable with Azure | Smaller team: cut scope or extend timeline. The modular monolith already suits a small team. |
| A8 | One Azure region is enough: **East US or East US 2** (closest to NYC); no multi-region DR | Multi-region doubles infra cost. |
| A9 | Menu has drinks with modifiers (size, milk, syrup, extra shot) and some food | Drives the Catalog data model. |
| A10 | US / New York data rules apply to loyalty customers: **NY SHIELD Act** (reasonable security safeguards, breach notification). GDPR only if we target EU customers. | Drives security and breach-response design. |

---

## 3. Architecture style: modular monolith first, microservices later

**Decision (D1, 7 December 2026):** start as a **modular monolith** that is built to be split into microservices when there is a real reason (a second shop, separate scaling, a separate team).

### 3.1 Why not microservices on day one
- One coffee shop produces a few thousand events per day. One application on one database handles that easily.
- Each microservice adds a deployment, a database, monitoring, contracts and failure modes. For a 2 to 3 person team that is weeks of work that does not sell coffee.
- One deployable means one pipeline, one container app, one migration job, one place to debug.

### 3.2 What makes it easy to split later
| Rule | How it is enforced |
|---|---|
| **One module = one future service.** Modules: Catalog, Ordering, Payments, Barista, Inventory, Loyalty, Notifications (section 6). | Separate projects: `CoffeeShop.<Module>` (internal) and `CoffeeShop.<Module>.Contracts` (public). |
| Modules reference **only other modules' `.Contracts`** projects, never their internals. | Architecture tests in CI (NetArchTest / ArchUnitNET); module types are `internal` by default. |
| **Each module owns its schema** (`catalog`, `ordering`, ...). Own `DbContext`, own migrations, no cross-schema joins or foreign keys. | One `DbContext` per module mapped to its schema only; architecture test checks it. |
| **State changes between modules go through integration events** written to the module's **outbox** and handled through an **inbox** (idempotent), exactly as between services. | Shared building blocks (section 7.4). |
| Each module consumes with **its own Kafka consumer group** (`ordering`, `payments`, ...), even inside one process. | Messaging building block. |
| Read-only queries between modules use a **module API interface** from `.Contracts` (e.g. `ICatalogQueries`), implemented in-process now and by an HTTP client after extraction. | Only queries; no commands across modules except through events. |
| Public HTTP routes are already grouped per module: `/api/<module>/...`; SignalR hubs per module. | After extraction a YARP gateway keeps the same URLs. |
| Each module registers itself (`AddCatalogModule()`, `MapCatalogModule()`) and can be **switched on or off by configuration** (`Modules:Catalog:Enabled`). | The same image can run with a subset of modules, which is step 1 of an extraction. |

### 3.3 Extraction playbook (when a module must become a microservice)
1. Run the same image as a second container app with only that module enabled; disable it in the main app. Its Kafka consumer group moves with it, so no messages change.
2. Move the module's schema to its own database (`pg_dump --schema`), change one connection string.
3. Replace the in-process implementation of its query interface with a typed HTTP client for the other modules.
4. Put a YARP gateway in front so client URLs stay the same.
5. Later, give the module its own host project and pipeline.

### 3.4 Risks that stay
- Kafka is still at-least-once: every handler must be idempotent.
- Discipline: the rules above only work if CI enforces them from the first commit.
- One process: a bug or memory leak in one module affects all of them. Mitigated by tests, health checks and fast rollback.

> ✅ **D16 decided 7 Dec 2026:** modules exchange events through **Kafka (Event Hubs) from day one**, each module with its own consumer group. Extracting a module is then a deployment change. An in-process transport exists only for unit/integration tests.

---

## 4. Business scope and features

### 4.1 User groups

| Actor | Main needs |
|---|---|
| Customer (walk-in) | Fast order, card or cash, receipt, loyalty points |
| Customer (online) | Browse menu, order ahead, pay online, pickup notification |
| Cashier / barista | POS on tablet, order queue on barista screen (KDS), mark ready |
| Shop manager | Menu and prices, stock, end-of-day report, staff accounts |
| Owner | Sales across shops, margins, top products |

### 4.2 Feature list and priority

| Feature | MVP | Phase 2 | Phase 3 |
|---|:-:|:-:|:-:|
| Menu with categories, modifiers, prices, availability | ✅ | | |
| Counter POS (tablet PWA) | ✅ | | |
| Barista / kitchen display (KDS), real-time | ✅ | | |
| Card payment via PSP terminal, cash payment | ✅ | | |
| Receipts (print / email) with NY sales tax shown; records kept 3+ years | ✅ | | |
| End-of-day (Z) report, cash drawer reconciliation, quarterly NY sales tax report export | ✅ | | |
| Staff login and roles | ✅ | | |
| Online pre-order and pay (web PWA) | | ✅ | |
| Loyalty points and rewards | | ✅ | |
| Ingredient-level inventory (recipes deduct stock) | basic | full | |
| Low-stock alerts, purchase orders to suppliers | | ✅ | |
| Notifications (order ready via SMS / email / push) | | ✅ | |
| Sales analytics dashboard (Power BI / Fabric) | | ✅ | |
| Multi-shop management | | | ✅ |
| Delivery platform integrations | | | ✅ |
| Staff scheduling / time tracking | | | ✅ (or buy SaaS) |

> **[DECIDE] D2:** Confirm MVP scope. The biggest swing factor is whether online ordering is in MVP (assumption A3).

### 4.3 Key business flows

**Counter order (happy path)**
1. Cashier builds the order on the POS. The Ordering module creates `Order` (status `Pending`).
2. The Payments module starts a terminal payment with the PSP. The customer taps the card.
3. PSP webhook confirms. Payment publishes `PaymentSucceeded`.
4. Ordering marks the order `Paid` and publishes `OrderPlaced`.
5. The Barista module shows the ticket on the KDS. The barista marks it `InProgress` then `Ready`.
6. Ordering publishes `OrderCompleted`. Inventory deducts ingredients by recipe. Loyalty adds points.

**Failure handling:** payment declined or timed out, so the order is `Cancelled` and nothing reaches the KDS. If an item is out of stock, Catalog has already marked it unavailable (published `MenuItemAvailabilityChanged`), so the POS hides it.

**Offline counter (assumption A6):** the POS PWA keeps the menu cached, queues orders locally (IndexedDB) with a client-generated `orderId` (UUIDv7) as idempotency key, and syncs when online. Card payments offline depend on the PSP terminal's offline mode (**to verify with the chosen PSP**). Cash always works, and in NYC it is **legally required** for in-person sales (section 10.1), so the cash flow must never depend on the internet.

---

## 5. Architecture overview

```mermaid
flowchart LR
    subgraph Clients
        POS[POS tablet PWA]
        KDS[Barista display]
        WEB[Customer web / PWA]
        ADM[Back-office admin]
    end

    FD[Azure Front Door + WAF]

    subgraph ACA[Azure Container Apps environment]
        subgraph HOST[CoffeeShop.Host - one container app]
            API[Minimal APIs /api/module/... + SignalR hubs]
            CAT[Catalog module]
            ORD[Ordering module]
            PAY[Payments module]
            BAR[Barista module]
            INV[Inventory module]
            LOY[Loyalty module - phase 2]
            NOT[Notifications module - phase 2]
        end
        WEBAPP[Static host for PWAs]
    end

    subgraph Data
        PG[(PostgreSQL Flexible Server<br/>one DB, schema per module)]
        RED[(Azure Managed Redis<br/>phase 2)]
        BLOB[(Blob Storage<br/>images, receipts)]
    end

    K{{Kafka<br/>Event Hubs Kafka endpoint}}
    PSP[(Payment provider)]
    LAKE[(Data Lake / Fabric)]

    POS & KDS & WEB & ADM --> FD
    FD --> API
    FD --> WEBAPP
    API --> CAT & ORD & PAY & BAR & INV & LOY
    CAT & ORD & PAY & BAR & INV & LOY & NOT <--> K
    CAT & ORD & PAY & BAR & INV & LOY & NOT --> PG
    PAY <--> PSP
    K -. Capture .-> LAKE
    CAT --> BLOB
```

**Core principles**
- **One deployable, many modules.** The host is only a composition root: it loads modules, maps their endpoints and runs their background workers. Business code lives in modules.
- **Clients call HTTP APIs** grouped by module (`/api/catalog/...`). **Module-to-module state changes go through integration events** (outbox → Kafka → inbox). Modules may call another module's read-only query interface from its `.Contracts`.
- **Each module owns its schema.** No module reads another module's tables. Data needed elsewhere is replicated through events (e.g. Ordering keeps a local copy of menu prices).
- **Transactional outbox** in every producing module, **inbox / idempotency table** in every consuming module.
- **Choreography** for the order flow (modules react to events), with Ordering as the owner of order state. If the flow grows complex, move to an orchestrated saga in Ordering.
- **Real-time UI** (KDS, order status) via SignalR hubs in the host (one hub per module). Single replica in MVP; Redis backplane or Azure SignalR Service when we scale out.
- **No API gateway at start.** Front Door (TLS, WAF, caching) sits directly in front of the host. A YARP gateway is added only when the first module is extracted (section 3.3), keeping the same URLs. Azure API Management is an option later if we expose APIs to partners.

---

## 6. Module catalogue

| Module | Responsibility | Owns data (schema) | Publishes | Consumes | HTTP API (`/api/<module>`) |
|---|---|---|---|---|---|
| **Catalog** | Menu, categories, modifiers, prices, recipes (BOM), availability, images; store settings and staff profiles | `catalog` | `MenuItemChanged`, `MenuItemAvailabilityChanged`, `PriceChanged`, `RecipeChanged`, `StoreSettingsChanged` | `StockLevelLow` / `StockDepleted` / `StockAdjusted` (auto mark unavailable / available) | menu read (cached), admin CRUD, staff PIN sessions |
| **Ordering** | Order lifecycle, cart, totals, NY sales tax by item category and dine-in / to-go, discounts, order status | `ordering` | `OrderCreated`, `OrderPlaced`, `OrderCancelled`, `OrderCompleted` | `PaymentSucceeded`, `PaymentFailed`, `OrderInProgress`, `OrderReady`, `MenuItemChanged`, `StoreSettingsChanged` | create order, get order, status hub (SignalR) |
| **Payments** | PSP integration, terminal sessions, tips, refunds, cash (with rounding rules), day close, receipts, tax reports | `payments` | `PaymentSucceeded`, `PaymentFailed`, `RefundIssued`, `ReceiptIssued` | `OrderCreated`, `OrderCancelled`, `StoreSettingsChanged` | start payment, PSP webhooks, reports |
| **Barista (KDS)** | Ticket queue, preparation status, station routing (bar / food) | `barista` | `OrderInProgress`, `OrderReady` | `OrderPlaced`, `OrderCancelled` | tickets + KDS hub (SignalR) |
| **Inventory** | Ingredients, stock levels, deductions by recipe, stock counts, suppliers (phase 2) | `inventory` | `StockLevelLow`, `StockDepleted`, `StockAdjusted` | `OrderCompleted`, `RecipeChanged` | stock, adjustments |
| **Loyalty & Customers** (phase 2) | Customer profile, points, rewards, consent | `loyalty` | `PointsEarned`, `PointsReversed`, `RewardRedeemed` | `OrderCompleted`, `OrderPlaced`, `OrderCancelled`, `RefundIssued` | profile, balance |
| **Notifications** (phase 2) | Email / SMS / push (Azure Communication Services) | `notifications` | none | `OrderReady`, `ReceiptIssued`, `StockLevelLow` | none |

**Host (`CoffeeShop.Host`)**: composition root, authentication, rate limiting, CORS, OpenAPI, health checks, SignalR hub mapping, background workers (outbox relays, Kafka consumers). No business logic.

**Front-end apps** (separate deployables, all call the host's HTTP API through Front Door):
- **POS** and **KDS**: tablet-first PWA. **[DECIDE] D3:** Blazor WebAssembly (one language, .NET 10) or React/TypeScript (larger ecosystem for offline PWA). Recommendation: **Blazor WebAssembly** to keep the team on one stack, unless you have front-end developers.
- **Customer web:** PWA, same tech as POS. Native mobile apps are phase 3 at the earliest.
- **Back-office:** Blazor (Server or WASM) admin portal.

**Inside each module** (same template for all):
- `CoffeeShop.<Module>` (internal implementation) + `CoffeeShop.<Module>.Contracts` (integration events, query interfaces, DTOs) + `CoffeeShop.<Module>.Tests`.
- ASP.NET Core Minimal APIs in a route group `/api/<module>`, vertical-slice folders (feature per folder).
- EF Core 10 with Npgsql, **one `DbContext` per module, default schema = module name**; migrations run by a separate job, not on startup.
- `BuildingBlocks.Messaging` for producer / consumer, outbox and inbox; its own consumer group.
- Module entry point: `AddXxxModule(builder)` and `MapXxxModule(app)`, switchable by `Modules:<Name>:Enabled`.
- Aspire ServiceDefaults on the host: OpenTelemetry, health checks (`/health`, `/alive`), resilience (`Microsoft.Extensions.Http.Resilience`), service discovery.

---

## 7. Messaging with Kafka

### 7.1 Broker choice

| Option | Pros | Cons | Monthly cost (est.) |
|---|---|---|---|
| **A. Event Hubs Standard, Kafka endpoint** (recommended for MVP) | Fully managed Azure-native, Entra ID / managed identity auth, very cheap at low volume, Capture to Data Lake | Not real Kafka: **no Kafka transactions, no Kafka Streams** (both preview and Premium/Dedicated only), only `gzip` compression on Premium+, max 7-day retention, 32 partitions per hub, 20 consumer groups per hub, compacted topics limited to 1 GB per partition | ~$25–$40 (1 throughput unit) |
| **B. Event Hubs Premium** | 90-day retention, more partitions, transactions/Streams preview, isolation | ~$700+/month per processing unit, too expensive for one shop | ~$700+ |
| **C. Confluent Cloud on Azure** (Azure Marketplace) | Real Apache Kafka: transactions, Kafka Streams, ksqlDB / Flink, **Confluent Schema Registry** (works with `Confluent.SchemaRegistry` .NET serializers), connectors | Third-party vendor and billing, API key auth instead of managed identity, usage pricing (eCKU) harder to predict | ~$0–$100 at our volume on Basic, verify with their estimator |
| **D. Self-hosted Kafka on AKS / VMs** | Full control | You operate Kafka: upgrades, storage, KRaft. Not reasonable for this team size. | VM cost + ops time |

**Recommendation:** **Option A** for MVP. The design below does not depend on Kafka transactions or Kafka Streams (we use the outbox pattern instead), so A is enough. Code uses the standard `Confluent.Kafka` client, so moving to Confluent Cloud (C) later is a configuration change, not a rewrite.

> **[DECIDE] D4:** Event Hubs Standard (A) or Confluent Cloud (C). Pick C if you want "real Kafka" features (Streams, Schema Registry with Confluent serializers, connectors) from day one.

**Local development:** Aspire runs a real Kafka container (`Aspire.Hosting.Kafka`, with Kafka UI). Integration tests use Testcontainers Kafka. The Event Hubs emulator also supports Kafka if we want closer parity.

**Authentication to Event Hubs:** SASL `OAUTHBEARER` with Entra ID tokens from the container app's **managed identity** (no connection strings in config). Fallback: SAS connection string from Key Vault.

### 7.2 Topic design

Naming: `<domain>.<entity>.<version>`, e.g. `ordering.order-events.v1`. One topic per aggregate stream, event type in a header.

| Topic | Producer | Key | Partitions | Retention | Consumers |
|---|---|---|---|---|---|
| `catalog.menu-events.v1` | Catalog | `menuItemId` | 2 | 7 days (compacted variant: `catalog.menu-snapshot.v1`) | Ordering, Inventory, Barista |
| `ordering.order-events.v1` | Ordering | `orderId` | 4 | 7 days | Payments, Barista, Inventory, Loyalty, Notifications |
| `payments.payment-events.v1` | Payments | `orderId` | 4 | 7 days | Ordering, Loyalty, Notifications |
| `barista.ticket-events.v1` | Barista | `orderId` | 2 | 7 days | Ordering, Notifications |
| `inventory.stock-events.v1` | Inventory | `ingredientId` | 2 | 7 days | Catalog, Notifications |
| `loyalty.points-events.v1` | Loyalty | `customerId` | 2 | 7 days | Notifications |
| `platform.retry.v1` / `platform.dlq.v1` (shared) | consumers | original key | 2 | 7 days | ops tooling |

Notes:
- **Key by `orderId`** for every order-related topic, so all events of one order stay in order on one partition.
- Partition counts are small on purpose. On Event Hubs Standard, **partition count cannot be changed after creation**, so we start slightly above need. 4 partitions already allow 4 parallel consumers.
- With Event Hubs Standard: one "event hub" = one Kafka topic, and Standard allows **only 10 event hubs per namespace**. So we use one shared `platform.retry.v1` and one shared `platform.dlq.v1` (origin topic in headers). That gives 6 main + 1 compacted + 2 shared = **9 of 10**. Phase 2 topics will need a second Standard namespace (cheap), Premium, or Confluent Cloud. This is a real constraint to weigh in D4.
- Long-term history (beyond 7 days) is kept through **Event Hubs Capture** to Data Lake (Avro files), not in Kafka.

### 7.3 Event contracts

- **Envelope:** [CloudEvents 1.0](https://cloudevents.io/) attributes in Kafka headers (`ce_id`, `ce_type`, `ce_source`, `ce_time`, `ce_specversion`), plus `traceparent` for distributed tracing, `storeId`, `correlationId`.
- **Payload format: [DECIDE] D5.**
  - With Event Hubs (A): **JSON** with JSON Schema, contracts in a shared versioned NuGet package `CoffeeShop.Contracts`, checked by contract tests in CI. Azure Schema Registry exists but is not wire-compatible with the Confluent serializers; adding it gives little at our scale.
  - With Confluent Cloud (C): **Protobuf or Avro** with Confluent Schema Registry and `BACKWARD` compatibility.
- **Versioning rules:** only add optional fields. Breaking change means a new event type (`OrderPlacedV2`) or new topic version (`.v2`), with both published during migration.
- Events carry the data consumers need (event-carried state transfer), e.g. `OrderPlaced` includes the line items, so Barista does not call Ordering.

### 7.4 Delivery guarantees and reliability patterns

| Concern | Pattern |
|---|---|
| DB write + publish must both happen | **Transactional outbox:** the module writes the business change and an `outbox_messages` row in one Postgres transaction. A background relay publishes and marks sent. |
| Duplicates (at-least-once) | **Inbox / idempotent consumer:** `processed_messages(message_id, consumer)` table, checked in the same transaction as the handler's DB changes. |
| Producer settings | `acks=all`, `enable.idempotence=true`, `max.in.flight=5`, linger ~5 ms |
| Consumer settings | manual commit **after** the DB transaction commits; `enable.auto.commit=false`; cooperative-sticky rebalancing |
| Poison messages | 3 in-process retries with backoff, then `retry` topic with delay, then `dlq`. DLQ alert in Azure Monitor. |
| Ordering | per key (per order). Never rely on cross-partition order. |
| Replays | consumers must tolerate re-reading from an earlier offset (idempotency makes this safe). |
| Schema / contract errors | fail fast to DLQ with error header; never crash-loop the consumer. |

**Library choice [DECIDE] D6:**
- **Option 1 (recommended): thin in-house wrapper** over `Confluent.Kafka` 2.x + our own outbox/inbox in `BuildingBlocks` (~1 to 2 weeks of work). Full control, no licence risk, and the team learns Kafka properly.
- **Option 2: Wolverine** (MIT licence) which has Kafka transport and a Postgres outbox built in. Faster start, but adds a framework with its own conventions.
- **Not recommended: MassTransit v9.** It moved to a commercial licence in 2026.

### 7.5 Autoscaling consumers

*In the modular monolith the whole host scales as one; MVP runs 1 replica (SignalR without backplane). The KEDA rule below applies to extracted modules and to the host once a backplane exists.*


Container Apps uses **KEDA's Kafka scaler** on consumer-group lag (works against the Event Hubs Kafka endpoint). Replicas cannot usefully exceed the partition count. Services serving the shop during opening hours keep `minReplicas=1` to avoid cold starts at the counter.

---

## 8. Database selection

### 8.1 Data characteristics per module

| Service | Data shape | Consistency need | Volume (1 shop / year) | Fit |
|---|---|---|---|---|
| Catalog | Hierarchical menu, modifiers, recipes (relational with some JSON) | Strong for admin writes; reads heavily cached | < 10 MB | Postgres (+ `jsonb` for modifier options) |
| Ordering | Orders, lines, modifiers, totals; money | **Strong ACID**, outbox | ~50k–100k orders, < 1 GB | Postgres |
| Payments | Payments, tips, refunds, cash drawer, tax records | **Strong ACID**, audit, never lose | < 1 GB | Postgres |
| Barista | Short-lived tickets | Moderate | tiny; purge after days | Postgres (or Redis in phase 2) |
| Inventory | Ingredients, stock movements (ledger) | Strong; ledger style | < 1 GB | Postgres |
| Loyalty | Customer profiles, points ledger | Strong for balances | small | Postgres |
| Notifications | Send log | Low | small | Postgres |
| Analytics | Historical events, aggregates | Eventual | grows | Data Lake + Fabric / Power BI |

### 8.2 Options compared

| Criterion | **PostgreSQL Flexible Server** | Azure SQL Database | Azure Cosmos DB |
|---|---|---|---|
| ACID transactions + outbox in same DB | ✅ | ✅ | Only within one partition key (transactional batch) |
| Fit for orders / payments / ledgers | Excellent | Excellent | Weaker (no joins, design around partition key) |
| .NET support | EF Core + Npgsql, excellent | EF Core, excellent | EF Core provider limited; SDK good |
| Cost at our size | **B1ms ~ $12/month compute (US), B2s/B2ms more**; one server hosts many DBs | Per-database pricing; free offer: 10 serverless DBs with 100k vCore-seconds / month each, which is **not enough for an always-on shop** (auto-pause means cold starts at the counter) | Serverless or provisioned RU; cheap at idle but each container / DB adds RU cost; hard to predict |
| Portability (avoid lock-in) | Open source, runs anywhere, Testcontainers trivial | SQL Server only | Azure only |
| JSON flexibility | `jsonb` with indexes | JSON functions | Native |
| Multi-region later | Read replicas, geo-backup | Geo-replication, failover groups | Native multi-region writes |

### 8.3 Recommendation

- **PostgreSQL Flexible Server for all modules**, as **one server, one database (`coffeeshop`), one schema per module** (`catalog`, `ordering`, `payments`, `barista`, `inventory`, `loyalty`, `notifications`). Each module has its own `DbContext`, migrations history table and outbox/inbox tables in its schema; there are **no cross-schema joins or foreign keys**. When a module is extracted, its schema moves to its own database (same or new server) with only a connection-string change.
  - Dev: Burstable **B1ms**.
  - Prod MVP: Burstable **B2s or B2ms**, 32 GB storage, automatic backups 7 to 35 days (use 35 for Payments data). **[DECIDE] D7:** zone-redundant HA (roughly doubles DB cost) for production. Recommendation: no HA at launch for one shop, revisit when the second shop opens. Point-in-time restore still covers data loss.
  - Connection pooling: built-in **PgBouncer** on Flexible Server, since many small container replicas open connections.
- **Why not polyglot (SQL + Postgres + Cosmos) from day one?** Each extra engine adds cost, skills, backups and monitoring with no benefit at this volume. "Schema per module" (later "database per service") is about **ownership**, not about different engines.
- **When Cosmos DB would make sense later:** a high-scale customer-facing feature with global reads (e.g. a mobile app catalogue for many countries), or a document-shaped store with very spiky load.
- **Redis (Azure Managed Redis), phase 2:** menu cache, rate limiting, SignalR backplane if not using Azure SignalR. Do **not** start on "Azure Cache for Redis": Basic/Standard/Premium retire on 30 Sep 2028 and Enterprise on 31 Mar 2027.
- **Blob Storage:** menu images (served via Front Door), receipt PDFs, exports.
- **Analytics:** Event Hubs Capture writes all events to ADLS Gen2. Power BI or Microsoft Fabric reads from there. No reporting queries on operational DBs.

> **[DECIDE] D8:** Confirm PostgreSQL as the single operational engine (recommended) vs Azure SQL (pick it if the team is much stronger in SQL Server).

### 8.4 Data rules
- Money as `numeric(12,2)` plus currency code; never floating point.
- All IDs are **UUIDv7** (time-ordered, good for indexes, client-generatable for offline POS).
- Every table has `store_id` from day one (multi-shop ready).
- Timestamps in UTC (`timestamptz`); shop time zone stored per store for reports.
- Soft-delete only where business needs it; personal data in Loyalty must support hard deletion (right to be forgotten).

---

## 9. Azure infrastructure

### 9.1 Resource list

| Resource | SKU (prod MVP) | Notes |
|---|---|---|
| Resource groups | `rg-coffeeshop-dev`, `rg-coffeeshop-prod` | Separate subscriptions later if budget allows |
| Azure Container Apps environment | Consumption (workload profiles) | One environment per stage; one app for `CoffeeShop.Host` and one for the static PWAs, both reached through Front Door |
| Azure Container Registry | Basic | Shared by dev and prod, images promoted by digest |
| Event Hubs namespace | Standard, 1 TU, auto-inflate to 2 | Kafka enabled by default on Standard |
| PostgreSQL Flexible Server | B2s / B2ms, 32 GB, PgBouncer on | One database, schema per module |
| Storage account | Standard LRS / ZRS | Blobs + Capture (ADLS Gen2) |
| Key Vault | Standard | PSP keys, any remaining secrets; RBAC mode |
| Managed identities | User-assigned, one for the host (one per extracted service later) | Access to Event Hubs, Postgres (Entra auth), Key Vault, Storage |
| Azure Front Door | Standard (Premium if WAF managed rules needed) | TLS, custom domain, caching for menu/images, WAF |
| Application Insights + Log Analytics | Pay-as-you-go, daily cap | Set a daily ingestion cap to control cost |
| Azure Communication Services | pay per use | Email / SMS (phase 2) |
| Entra ID / Entra External ID | Free tiers at our scale | Staff and customers |

### 9.2 Networking
- **MVP:** Container Apps environment with VNet integration; Postgres with **public access disabled** using VNet integration (private access). Event Hubs and Key Vault via public endpoints with firewall + Entra auth (private endpoints cost extra per endpoint per month).
- **Later / stricter:** private endpoints for Event Hubs, Key Vault, Storage; Front Door Premium with Private Link to Container Apps.
- **Shop network:** POS tablets and KDS on a separate Wi-Fi/VLAN from guest Wi-Fi. Backup 4G/5G router for internet failover (cheap and removes most offline pain).

### 9.3 Infrastructure as code
- **Bicep**, generated initially by Aspire (`azd init` / `aspire publish`) and then committed and owned by us in `infra/`.
- **[DECIDE] D9:** Bicep (recommended, Azure-only, native Aspire/azd path) vs Terraform (if multi-cloud or existing Terraform skills).

### 9.4 Region
Use **East US** (Virginia) or **East US 2** as the primary region. Both are close to New York (low latency for the POS) and offer all services above (Front Door is global). There is no US law requiring the data to stay in New York State. Paired region for geo-backup: West US / Central US (Azure-managed pairing).

---

## 10. Security, identity and compliance

| Area | Plan |
|---|---|
| Staff identity | Entra ID; app roles `Cashier`, `Barista`, `Manager`, `Owner`, `Admin`. POS uses quick PIN switch on a device that is signed in with a device/shop account. |
| Customer identity | Entra External ID (email OTP, Google / Apple sign-in) for online ordering and loyalty. Guest checkout allowed. |
| Module-to-module | In-process boundaries enforced by architecture tests; events via Kafka with managed identity auth. After extraction: internal ingress, gateway validates JWT, services re-validate audience/roles. |
| Secrets | No secrets in code or GitHub. Managed identities first, Key Vault for third-party keys (PSP). GitHub → Azure via OIDC federated credentials. |
| Payments / PCI DSS | Card data never touches our systems: PSP terminals (ideally P2PE) and PSP hosted payment page / SDK for online. Target the smallest SAQ type. Verify PSP webhooks with signatures; idempotency keys on every payment call. |
| Tax and receipts | New York rules, see **section 10.1**. No fiscal device is needed in the US. |
| Personal data | Only Loyalty stores personal data. Consent flags, export and deletion endpoints, retention policy. Events carry `customerId`, not names/emails. NY SHIELD Act: documented security program and breach notification process. **Do not use biometrics** (face / fingerprint login or loyalty): NYC requires signage and restricts biometric data in food and retail businesses. |
| OWASP | Input validation, rate limiting at Gateway, WAF at Front Door, dependency scanning (Dependabot), container scanning (Defender for Cloud or Trivy in CI), secret scanning. |
| Audit | Payments and Inventory keep append-only ledgers; admin actions logged with user id. |

### 10.1 New York City and New York State requirements

The shop is in **Manhattan, NYC**. This section lists the rules that change the software. **It is a technical summary, not legal or tax advice:** confirm with an NY accountant and lawyer in phase 0 (budget a few hours of each).

#### Sales tax

| Rule | What the software must do |
|---|---|
| Combined rate in NYC is **8.875%** (NY State 4% + NYC 4.5% + Metropolitan Commuter Transportation District 0.375%). | Tax rate is **configuration per store**, never hard-coded. Each store row stores its jurisdiction and rate with an effective date, so a rate change or a second shop outside NYC needs no code change. |
| **Hot drinks and anything eaten in the shop are taxable.** Sandwiches and food heated or prepared to order are taxable even to go. | Every menu item has a `TaxCategory` (e.g. `PreparedFoodAndDrink`, `PackagedGroceryFood`). |
| **To-go food can be exempt** only if it is unheated **and** sold in the same form and packaging as a grocery store sells it (example in the NY bulletin: a dozen bagels to go is exempt; a toasted bagel with cream cheese to go is taxable; iced coffee to go is taxable). | Orders carry a **consumption mode** (`DineIn` / `ToGo`). Tax is computed per line from `TaxCategory` + consumption mode. The POS asks "for here or to go?" as the first step. |
| If taxable and exempt items are sold **together for one price** (a combo or bundle), the **whole price is taxable**. | Combos / meal deals are flagged and taxed in full. |
| **Voluntary tips are not taxable.** A mandatory gratuity is only tax-free if it is separately shown, called a "tip" or "gratuity", and **all** of it goes to employees. Any other **service charge is taxable**, and **delivery fees** for taxable food are taxable. | Tips are a separate, non-taxable payment line. We **do not add automatic service charges** in MVP. Delivery fees (phase 3) are taxable lines. |
| Rounding | Compute tax on the order's taxable subtotal and round half-up to the cent. Accountant to confirm method before go-live. |
| Records: guest checks / register data kept **at least 3 years**. Filing: new vendors file **quarterly** (form ST-100) while taxable receipts stay under $300,000 per quarter; above that, monthly. | Order, payment and tax data are retained **7 years** (covers federal and state needs; accountant to confirm). Reporting provides a **quarterly sales tax report** (taxable vs exempt sales, tax collected) ready for the ST-100 return. |
| Before the first sale the business needs an NY **Certificate of Authority** (sales tax registration). | Business task, not software, but a go-live blocker. Store the certificate number in store settings and print it where the accountant advises. |

> **[DECIDE] D14:** Buy tax calculation (Stripe Tax, Avalara, etc.) or build our simple rule table. Recommendation: **build** for MVP (one jurisdiction, a few categories, rules reviewed by the accountant); revisit when opening outside NYC or selling online across states.

#### Cash must be accepted

| Rule | What the software must do |
|---|---|
| **NYC law** (NYC Admin. Code § 20-840) and, since 2026, a matching **NY State law** require food stores and retail establishments to **accept cash for in-person sales**. NYC guidance names "a coffee shop that accepts only app payments for in-store orders" as a violation. Penalties up to $1,000 for a first violation and $1,500 for each later one. | **Cash is a first-class payment method in MVP**, not an afterthought. The POS must take cash even when the internet, the PSP or Azure is down (offline queue, section 4.3). |
| Online / phone orders paid off-premises may be card-only. But an app or kiosk used **for paying in the shop** must still allow cash. | Online pre-order (phase 2) can be card-only. Any in-store kiosk or "order and pay on your phone at the table" flow must offer "pay cash at the counter". |
| The State law does **not** require accepting bills over $20, and **forbids charging cash customers more** than card customers. | Configurable max accepted bill. **Cash rounding** (US pennies are no longer minted) must **only round in the customer's favour** (round the cash total down to the nickel), never up. Rounding difference is recorded per order for the books. |

#### Card surcharges and pricing

| Rule (NY General Business Law § 518, effective Feb 2024) | What the software must do |
|---|---|
| A credit card surcharge may not exceed what the card company charges the business. | Recommendation: **no surcharges** in MVP (simplest and customer-friendly). |
| If used, prices must be shown **including** the surcharge, or as **two prices** (cash and credit) before checkout. A separate "processing fee" line on the receipt is **not allowed**. Debit cards are not covered by this law. | If you ever enable dual pricing, Catalog stores both prices and the menu boards / POS / online menu show both. Never add a fee line at checkout. |

> **[DECIDE] D15:** No card surcharge (recommended) vs dual cash/credit pricing.

#### Tips and staff pay

| Rule | What the software must do |
|---|---|
| Tips belong to employees. NYC food service minimum wage is $17.00/hour; a tip credit is possible only under strict conditions (cash wage at least $11.35, limits on non-tipped work, and minimum average tips). Overtime has its own tip-credit rules. | Tips are recorded per order and per payment, with the staff on shift. The day-close report shows **card tips and cash tips per shift**, exportable to payroll. |
| Tip pooling, deducting card fees from card tips, and tip payout timing have specific NY rules. | **Do not** build any automatic tip deduction or split logic until an employment lawyer approves the policy. MVP: record and report only. |
| Payroll, scheduling, sick leave (NYC Earned Safe and Sick Time Act) and the NYC Fair Workweek law (applies to fast food chains with 30+ locations nationally, so not to a single shop today) | **Buy, don't build:** use a payroll / scheduling SaaS. This is why staff scheduling stays out of our scope (section 4.2). |

#### Other NYC items that touch the software

| Topic | Impact |
|---|---|
| **Third-party delivery apps** (phase 3): NYC caps the fees that delivery apps may charge restaurants (verify current caps before phase 3). | Track the commissions we are charged per platform in reports so the owner can check them. |
| **Calorie labelling / sodium warnings**: NYC rules apply to chains with 15 or more locations. | Not needed now. Catalog keeps optional `calories` / `allergens` fields so menus can show them later. |
| **Allergens**: not a mandatory menu label for a single shop, but customers ask. | Catalog stores allergens per item and modifier; POS shows them. |
| **Accessibility (ADA)** for the customer website and online ordering | Customer web app targets **WCAG 2.2 AA** (web accessibility lawsuits are common in New York). |
| **PCI DSS** | Same as above: card data only in PSP devices / hosted fields. |

#### PSP choice for NYC (D10)

All major US processors work in NYC. Short list for a café with counter + online: **Stripe (Terminal + Payments)**, **Adyen** (better rates at higher volume, higher entry bar), **Square** (strong in cafés but its own POS ecosystem; using only its APIs + readers is possible), **Toast / Clover** (mostly sell their own POS, which overlaps with what we build). Requirements for the PSP: card-present terminals with an API (not just their own POS app), tipping on terminal, offline / store-and-forward mode, webhooks, Apple Pay / Google Pay, US sales tax not forced through their POS.

Recommendation: **Stripe Terminal + Stripe Payments** for the best developer experience and .NET SDK, unless the owner gets a much better rate from another processor.

---

## 11. Observability and operations

- **OpenTelemetry** in the host via Aspire ServiceDefaults: traces, metrics, logs, tagged with the module name. Trace context propagates through Kafka headers, so one trace shows POS → Ordering → Kafka → Barista.
- **Azure Monitor / Application Insights** in the cloud, Aspire dashboard locally.
- **Key dashboards:** orders per hour, payment success rate, order-to-ready time (barista SLA), consumer lag per group, DLQ count, error rate per module.
- **Alerts (to email / Teams / phone):** payment failures > 5% in 10 min; any DLQ message; consumer lag > 1 min during opening hours; Postgres CPU > 80%; Gateway 5xx.
- **Health checks** for ACA liveness/readiness.
- **Runbooks** in `docs/runbooks/`: "PSP down", "internet down at shop", "DLQ replay", "restore Postgres to point in time", "rotate PSP key".
- **Backups:** Postgres automated + monthly restore test. Event history in Capture.
- **Cost control:** Azure budgets with alerts at 50/80/100%; Log Analytics daily cap; scale dev to zero at night.

---

## 12. Repository layout and engineering standards

Single **monorepo** on GitHub (private), e.g. `coffee-shop`:

```
coffee-shop/
├─ README.md
├─ docs/
│  ├─ adr/                        # architecture decision records
│  ├─ runbooks/
│  └─ diagrams/
├─ src/
│  ├─ AppHost/                    # Aspire AppHost (local orchestration + deployment model)
│  ├─ ServiceDefaults/            # OpenTelemetry, health, resilience, discovery
│  ├─ Host/                       # CoffeeShop.Host: the one deployable (composition root)
│  ├─ BuildingBlocks/
│  │  ├─ Messaging/               # Kafka producer/consumer, outbox, inbox, retry/DLQ
│  │  ├─ Persistence/             # EF Core conventions, UUIDv7, money type, schema per module
│  │  ├─ Security/                # auth, roles, ICurrentUser
│  │  └─ Modularity/              # IModule, module registration, enable/disable
│  ├─ Modules/
│  │  ├─ Catalog/   (CoffeeShop.Catalog, CoffeeShop.Catalog.Contracts, CoffeeShop.Catalog.Tests)
│  │  ├─ Ordering/
│  │  ├─ Payments/
│  │  ├─ Barista/
│  │  ├─ Inventory/
│  │  ├─ Loyalty/
│  │  └─ Notifications/
│  └─ Web/
│     ├─ Pos/                     # POS + KDS PWA
│     ├─ Customer/                # customer ordering PWA (phase 2)
│     └─ Admin/                   # back-office
├─ tests/
│  ├─ Architecture/               # module boundary rules
│  ├─ Integration/                # Aspire.Hosting.Testing, Testcontainers
│  ├─ Contracts/                  # event schema / compatibility tests
│  └─ Load/                       # k6 or Azure Load Testing scripts
├─ infra/                         # Bicep modules, per-environment parameters
├─ .github/workflows/
├─ Directory.Build.props          # net10.0, nullable, warnings as errors, analyzers
├─ Directory.Packages.props       # central package management
└─ global.json                    # pin .NET 10 SDK
```

**Standards**
- `net10.0`, C# 14, nullable enabled, `TreatWarningsAsErrors`, .NET analyzers, `dotnet format` in CI.
- Central package management; Dependabot weekly.
- Conventional commits; PRs need one review and green CI; `main` protected.
- **Module boundaries are tested in CI** (section 3.2). A PR that references another module's internals or schema fails.
- One deployable today; each module is ready to become its own deployable (section 3.3).
- **Upgrade policy:** stay on .NET 10 LTS (support ends 14 Nov 2028). Plan move to .NET 12 LTS (expected Nov 2027) during 2028. Keep Aspire on the latest version, since only the latest Aspire release is supported.

---

## 13. Testing strategy

| Level | Tools | What |
|---|---|---|
| Unit | xUnit v3, FluentAssertions-style assertions (or Shouldly), NSubstitute | Domain logic: pricing, taxes, modifiers, recipe deductions, points |
| Architecture | NetArchTest / ArchUnitNET | Modules use only other modules' `.Contracts`; each `DbContext` maps only its own schema |
| Integration (per module) | Testcontainers (PostgreSQL, Kafka), `WebApplicationFactory` with only that module enabled | API + DB + outbox/inbox against real Postgres and Kafka |
| End-to-end (system) | `Aspire.Hosting.Testing` | Full counter-order flow across modules |
| Contract | JSON Schema / Protobuf compatibility checks in CI | No breaking event changes |
| UI | Playwright | POS order, KDS ticket appears, offline queue sync |
| Load | k6 or Azure Load Testing | 3× expected peak (e.g. 900 orders/hour), Kafka lag stays < 5 s |
| Chaos / resilience | Kill a consumer, drop PSP, cut DB | Orders not lost or duplicated |
| Pilot | Real shop, staff, a "soft opening" week | Real-world usability on tablets |

Target: domain logic ≥ 80% coverage; every event handler has an idempotency test (process same message twice → same result).

---

## 14. CI/CD and environments

| Environment | Purpose | Infra size | Deploy trigger |
|---|---|---|---|
| Local | Development | Aspire containers | `dotnet run` on AppHost |
| Dev (Azure) | Integration, demos | Smallest SKUs, scale to zero at night | Merge to `main` |
| Prod | The shop | Section 9 | Manual approval on a release tag |

(A separate staging environment is optional; add it before the second shop.)

**Pipeline (GitHub Actions)**
1. PR: restore, build, format check, unit tests, integration tests (Testcontainers), contract tests, CodeQL / dependency / secret scan.
2. Main: build **one** container image for `CoffeeShop.Host` (`dotnet publish /t:PublishContainer`, no Dockerfile needed) plus the PWA static host, push to ACR, tag with commit SHA, deploy to Dev via `azd deploy` or Bicep + `az containerapp update`.
3. Release tag: same image digests promoted to Prod after manual approval; DB migrations of all modules run as one ACA **job** before the new revision takes traffic.
4. Rollback: ACA revisions (switch traffic to previous revision). Migrations must be backward compatible (expand → migrate → contract).

---

## 15. Roadmap and milestones

Assumes a team of 2 to 3 developers. Weeks are cumulative and approximate.

| Phase | Weeks | Deliverables | Exit criteria |
|---|---|---|---|
| **0. Discovery & decisions** | 1–2 | Answers to section 2 and 17, PSP chosen, NY sales tax registration (Certificate of Authority) started, accountant review of tax categories, employment lawyer review of tip policy, wireframes for POS/KDS, ADRs 1–10 | All [DECIDE] items closed |
| **1. Foundation** | 3–5 | Repo, modular host + module template + architecture tests, Aspire AppHost, ServiceDefaults, BuildingBlocks (Kafka wrapper, outbox, inbox), CI, Bicep for Dev, Event Hubs + Postgres in Dev, walking skeleton: one event flowing end-to-end in Azure | Trace visible across 2 modules (through Kafka) in App Insights |
| **2. Core ordering** | 6–9 | Catalog (menu admin + read), Ordering, Barista/KDS with SignalR, POS PWA basic, host API surface, staff auth | Order placed on POS appears on KDS in < 2 s |
| **3. Payments & receipts** | 10–12 | PSP integration (terminal + webhooks), tips, cash with customer-favourable rounding, refunds, receipts with NY tax, Z-report, quarterly sales tax report | Card and cash sales reconcile with PSP report; accountant signs off tax report |
| **4. Inventory basic + hardening** | 13–14 | Recipe-based stock deduction, low-stock alert, offline POS queue, load tests, runbooks, alerts, backups tested, Prod environment | Load test passes, restore test done, security checklist done |
| **5. Pilot & go-live** | 15–16 | Staff training, soft opening, fix list, go-live | One full week of real sales without data loss |
| **6. Phase 2** | +6–10 | Online ordering, Loyalty, Notifications, analytics (Capture → Power BI), Managed Redis | |
| **7. Phase 3** | later | Multi-shop, delivery platforms; extract modules into microservices **when needed** (section 3.3) | |

**Critical path:** PSP integration (phase 3), NY Certificate of Authority, and the tablet / terminal hardware. Start PSP contract and hardware ordering in phase 0, since merchant onboarding can take weeks.

---

## 16. Cost estimate

**Estimates only (USD, pay-as-you-go, one region, December 2026).** Verify every line in the Azure pricing calculator; many Azure price pages do not show prices without a region selected.

| Item | Dev / month | Prod MVP / month | Notes |
|---|---|---|---|
| Container Apps (2 apps: host + PWA static host) | $0–$10 | $20–$70 | Free grant per subscription: 180k vCPU-s, 360k GiB-s, 2M requests per month. Prod keeps `minReplicas=1` for the host during opening hours. |
| Event Hubs Standard (1 TU) | $22–$30 | $25–$45 | + small ingress charge; Capture billed extra if enabled (phase 2) |
| PostgreSQL Flexible | ~$12 (B1ms) + storage | $30–$70 (B2s/B2ms) + storage/backup | HA would roughly double |
| Container Registry Basic | ~$5 | shared | |
| Front Door Standard | — | ~$35+ | Base fee + traffic |
| App Insights / Log Analytics | $5–$10 | $10–$40 | Set daily cap |
| Key Vault, Storage, misc | ~$2 | $5–$10 | |
| Azure Managed Redis (phase 2) | — | +$30–$60 | optional |
| **Total** | **≈ $35–$70** | **≈ $130–$300** | |

Not included: PSP fees (per transaction, usually the biggest running cost), tablets/terminals/printers, accountant / legal review, sales tax SaaS if chosen (D14), domain, M365/Entra licences for staff, developer time.

**Cheaper alternative if budget is tight:** Confluent Cloud Basic instead of Event Hubs (usage based), scale the host to zero outside opening hours. **More expensive triggers:** Event Hubs Premium (~$700+/month), Postgres HA, private endpoints, Front Door Premium.

---

## 17. Decisions needed from you

| ID | Decision | Options | Recommendation |
|---|---|---|---|
| D1 | Architecture style | ✅ **Decided 7 Dec 2026: modular monolith first**, microservice-ready modules (section 3) | Done |
| D2 | MVP scope | Counter only / counter + online | Counter only for MVP; online in phase 2 |
| D3 | Front-end tech | Blazor WASM / React | Blazor WASM (one stack) unless you have FE devs |
| D4 | Kafka broker | Event Hubs Standard / Confluent Cloud | Event Hubs Standard |
| D5 | Event format | JSON + contracts package / Avro-Protobuf + Schema Registry | JSON (with Event Hubs) |
| D6 | Messaging library | Own thin wrapper / Wolverine | Own thin wrapper over Confluent.Kafka |
| D7 | DB high availability | None at launch / zone-redundant HA | None at launch, revisit with shop #2 |
| D8 | Database engine | PostgreSQL / Azure SQL | PostgreSQL |
| D9 | IaC | Bicep / Terraform | Bicep |
| D10 | Payment provider | Stripe / Adyen / Square | Stripe Terminal + Payments (section 10.1) |
| D11 | ~~Country~~ | ✅ Manhattan, NYC | Done |
| D12 | Azure region | East US / East US 2 | East US 2 |
| D13 | Team and budget | — | Confirms the timeline in section 15 |
| D14 | Sales tax engine | Build rule table / buy (Stripe Tax, Avalara) | Build for MVP |
| D15 | Card surcharge | None / dual cash-credit pricing | None |
| D16 | Event transport inside the monolith | ✅ **Decided 7 Dec 2026: Kafka (Event Hubs) from day one** | Done |

---

## 18. Risk register

| # | Risk | Likelihood | Impact | Mitigation |
|---|---|---|---|---|
| R1 | Module boundaries erode inside the monolith, making a later split expensive | Medium | High | Architecture tests in CI, `.Contracts`-only references, schema per module, events between modules, module on/off switch |
| R1b | One process: a fault in one module affects the whole shop | Low | High | Tests, health checks, fast rollback by revision; extract a module if it keeps causing incidents |
| R2 | Wrong sales tax treatment (dine-in vs to-go, combos) | Medium | High (back taxes, penalties) | Tax categories reviewed by an NY accountant; tax report checked against PSP and cash totals each quarter |
| R2b | Cash not accepted during an outage (NYC / NY State cash laws) | Low | High (fines up to $1,000 / $1,500) | Offline-capable POS, cash flow independent of PSP and cloud, staff runbook |
| R3 | Internet outage at the shop | High (over a year) | High | Offline POS queue, 4G backup router, PSP offline mode |
| R4 | Duplicate or lost events | Medium | High | Outbox, inbox, idempotency tests, DLQ alerts |
| R5 | Event Hubs Kafka gaps (no transactions/Streams on Standard) | Low (design avoids them) | Medium | Outbox instead of transactions; path to Confluent Cloud kept open |
| R6 | Cloud cost creep | Medium | Medium | Budgets, alerts, log caps, scale-to-zero in dev |
| R7 | PSP onboarding delay | Medium | High | Start in week 1; mock PSP for development |
| R8 | Cold starts at the counter | Medium | Medium | `minReplicas=1` for POS-critical apps during opening hours |
| R9 | Single region outage | Low | High | Accept for MVP; offline POS covers short outages; geo-backup for Postgres |
| R10 | Key person dependency | Medium | Medium | ADRs, runbooks, pair work, this README |
| R11 | Event contract drift between modules | Medium | Medium | Contracts package + contract tests in CI |

---

## 19. Architecture decision records (ADR) backlog

To write in `docs/adr/` during phase 0–1, one page each (context, decision, consequences):

1. ADR-001 Modular monolith first, microservice-ready modules (D1, D16)
2. ADR-002 .NET 10 LTS and Aspire
3. ADR-003 Azure Container Apps over AKS / App Service (one app now, more after extraction)
4. ADR-004 Kafka broker: Event Hubs Standard (D4)
5. ADR-005 Transactional outbox and idempotent consumers
6. ADR-006 Event envelope (CloudEvents) and format (D5)
7. ADR-007 PostgreSQL, schema per module in one database (D7, D8)
8. ADR-008 Identity: Entra ID + External ID
9. ADR-009 Payments via PSP, PCI scope minimisation (D10)
13. ADR-013 Sales tax model for New York (D14)
14. ADR-014 Cash handling, rounding and surcharges (D15)
10. ADR-010 Offline-capable POS
11. ADR-011 Bicep + azd, GitHub Actions with OIDC (D9)
12. ADR-012 Topic naming, keys, partitions, retention

---

## 20. Sources

Checked on 5–6 December 2026.

- .NET support policy (.NET 10 LTS to 14 Nov 2028; .NET 11 STS released 10 Nov 2026): https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core
- Aspire support policy (only latest release supported; Aspire 17.0 on 17 Nov 2026): https://aspire.dev/support/
- Event Hubs for Apache Kafka overview (supported tiers, transactions and Streams in preview on Premium/Dedicated, gzip only on Premium/Dedicated): https://learn.microsoft.com/en-us/azure/event-hubs/azure-event-hubs-apache-kafka-overview
- Kafka transactions on Event Hubs (public preview): https://learn.microsoft.com/azure/event-hubs/apache-kafka-transactions
- Event Hubs tiers comparison (partitions, retention, consumer groups, compaction): https://learn.microsoft.com/en-us/azure/event-hubs/compare-tiers
- Event Hubs quotas: https://learn.microsoft.com/azure/event-hubs/event-hubs-quotas
- Event Hubs pricing: https://azure.microsoft.com/pricing/details/event-hubs/
- Event Hubs emulator with Kafka support: https://techcommunity.microsoft.com/blog/messagingonazureblog/introducing-kafka-support-in-event-hubs-emulator/4304469
- Aspire Kafka integration: https://aspire.dev/integrations/messaging/apache-kafka
- Aspire Azure Event Hubs integration: https://aspire.dev/integrations/cloud/azure/azure-event-hubs
- Confluent.Kafka .NET client: https://www.nuget.org/packages/Confluent.Kafka
- Confluent Cloud billing dimensions (eCKU model): https://docs.confluent.io/cloud/current/billing/billing-dimensions.html
- Confluent vs Event Hubs (vendor view): https://www.confluent.io/compare/kafka-vs-azure-event-hubs/
- Azure Cache for Redis retirement FAQ: https://learn.microsoft.com/azure/azure-cache-for-redis/retirement-faq
- Azure Database for PostgreSQL Flexible Server pricing: https://azure.microsoft.com/pricing/details/postgresql/flexible-server/
- B1ms price reference: https://www.bytebase.com/dbcost/azure-flexible/instance/B1ms/
- Azure SQL Database free offer: https://techcommunity.microsoft.com/blog/azuresqlblog/-/4471390
- Azure Container Apps pricing (free grant): https://azure.microsoft.com/pricing/details/container-apps/
- Container Apps scaling (KEDA): https://learn.microsoft.com/azure/container-apps/scale-app
- MassTransit licence change: https://milanjovanovic.tech/blog/mediatr-and-masstransit-going-commercial-what-this-means-for-you
- NYC sales tax rate breakdown (8.875%): https://trykintsugi.com/sales-tax-guides/usa/new-york/new-york-city.md
- NY Tax Bulletin ST-806, sales by restaurants and similar establishments (to-go rules, tips, service charges, record keeping): https://tax.ny.gov/pubs_and_bulls/tg_bulletins/st/sales_by_restaurants.htm
- NY sales tax filing frequency: https://www.tax.ny.gov/pubs_and_bulls/tg_bulletins/st/filing_requirements_for_sales_and_use_tax_returns.htm
- NYC cashless ban guidance for app-based transactions (DCWP, May 2026): https://www.nyc.gov/assets/dca/downloads/pdf/businesses/CashlessBanGuidance-AppBasedTransactions.pdf
- New York State cash acceptance law (Holland & Knight summary): https://hklaw.com/en/insights/publications/2025/12/new-york-state-enacts-cash-acceptance-law
- NY Attorney General consumer alert on the state cash law: https://ag.ny.gov/press-release/2026/attorney-general-james-notifies-new-yorkers-about-new-state-law-requiring-stores
- NY credit card surcharge law (Feb 2024): https://www.governor.ny.gov/news/governor-hochul-announces-new-law-clarify-disclosure-credit-card-surcharges-goes-effect-sunday
- NY DOL minimum wage for tipped workers: https://dol.ny.gov/minimum-wage-tipped-workers
