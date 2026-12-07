# T01 · Write ADRs for the closed decisions

**Phase:** 0 Discovery & decisions (weeks 1–2) · **Owner:** tech lead + owner · **Estimate:** M

## Goal
All decisions were closed with the owner on **7 December 2026** and recorded in [`docs/decisions.md`](../../decisions.md). This task turns the architectural ones into one-page ADRs in `docs/adr/`, so later work (and AI assistants) can see the context and consequences of each choice.

## Plan refs
§2 (assumptions), §3 (D1, D16), §16 (D13 budget), §17 (D1–D16), §19 (ADR backlog).

## Depends on
None.

## Scope
**In:** ADR-001 to ADR-016 (table below); keep `docs/decisions.md` as the index of decisions.
**Out:** legal / tax / PSP contract work (T02); wireframes (T03).

## Design

### Decisions (closed)
| ID | Answer |
|---|---|
| D1 | Modular monolith first |
| D2 | Counter-only MVP (+ manual sold-out); online, loyalty, notifications, inventory, offline POS in phase 2 |
| D3 | Blazor WebAssembly |
| D4 | Event Hubs Standard |
| D5 | JSON |
| D6 | Own thin wrapper over Confluent.Kafka |
| D7 | No HA at launch |
| D8 | PostgreSQL, schema per module |
| D9 | Bicep |
| D10 | Stripe Terminal + Stripe Payments |
| D12 | East US 2 |
| D13 | One developer with AI assistants; Azure < $100/month; one environment, no Front Door |
| D14 | Build the tax rule table |
| D15 | No card surcharge |
| D16 | Kafka between modules from day one |

### ADR format (`docs/adr/NNN-title.md`)
```
# ADR-NNN Title
Status: Proposed | Accepted | Superseded by ADR-XXX
Date: YYYY-MM-DD
## Context
## Decision
## Consequences (good, bad, follow-up tasks)
```

### ADRs to write
| ADR | Title | Decision IDs |
|---|---|---|
| 001 | Modular monolith first, microservice-ready modules (module rules, extraction playbook) | D1, D16 |
| 002 | .NET 10 LTS and Aspire | — |
| 003 | Azure Container Apps over AKS / App Service (one app now, more after extraction) | — |
| 004 | Kafka broker: Event Hubs Standard | D4 |
| 005 | Transactional outbox and idempotent consumers | — |
| 006 | Event envelope (CloudEvents) and JSON format | D5 |
| 007 | PostgreSQL, one database with schema per module | D7, D8 |
| 008 | Identity: Entra ID + External ID, POS PIN switch | — |
| 009 | Payments via PSP, PCI scope minimisation | D10 |
| 010 | Offline-capable POS | — |
| 011 | Bicep + azd, GitHub Actions with OIDC, one Azure environment with candidate revisions | D9, D13 |
| 012 | Topic naming, keys, partitions, retention | — |
| 013 | Sales tax model for New York | D14 |
| 014 | Cash handling, rounding and surcharges | D15 |
| 015 | Store settings and staff PINs live in Catalog **(design choice, see T14/T17)** | — |
| 016 | Reports (Z report, sales tax) owned by Payments **(design choice, see T27/T28)** | — |

## Acceptance criteria
1. ADR-001 to ADR-016 exist in `docs/adr/` with status `Accepted`, each linking to its row in `docs/decisions.md`.
2. ADR-003/011 record the cost trade-offs of D13 (no dev environment, no Front Door, scale to zero at night).
3. If a decision is revisited later, a new ADR supersedes the old one and the tasks listed in the [index](README.md#decision-impact) are updated.

## Tests
None (documentation task).
