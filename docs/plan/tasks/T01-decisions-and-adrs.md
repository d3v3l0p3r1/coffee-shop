# T01 · Close open decisions and write ADRs 001–014

**Phase:** 0 Discovery & decisions (weeks 1–2) · **Owner:** tech lead + owner · **Estimate:** M

## Goal
Every remaining **[DECIDE]** item in the plan has a recorded answer (D1 and D16 were decided on 7 Dec 2026), and each architectural choice has a one-page ADR in `docs/adr/`, so that all later tasks build on fixed ground.

## Plan refs
§2 (assumptions A1–A10), §3 (D1), §17 (D1–D15), §19 (ADR backlog).

## Depends on
None. Runs in parallel with T02 and T03.

## Scope
**In:** validating assumptions A1–A10; answering D2–D10, D12–D15 (D1, D11, D16 already closed); writing ADR-001 to ADR-016; updating the plan if an answer differs from the recommendation.
**Out:** legal / tax / PSP contract work (T02); wireframes (T03).

## Design

### Decision workshop
One 2-hour session with the owner, then follow-ups. For each item record: decision, date, who decided, reason, and which tasks change (use the [decision impact table](README.md#decision-impact)).

| ID | Question | Recommended | Who decides |
|---|---|---|---|
| D1 | ✅ Decided 7 Dec 2026: modular monolith first, microservice-ready modules | — | Owner |
| D16 | ✅ Decided 7 Dec 2026: Kafka (Event Hubs) between modules from day one | — | Owner |
| D2 | Online ordering in MVP? | No, phase 2 | Owner |
| D3 | Blazor WASM or React | Blazor WASM | Tech lead (depends on team) |
| D4 | Event Hubs Standard or Confluent Cloud | Event Hubs Standard | Tech lead |
| D5 | JSON or Avro/Protobuf | JSON | Tech lead (follows D4) |
| D6 | Own Kafka wrapper or Wolverine | Own wrapper | Tech lead |
| D7 | Postgres HA at launch | No | Owner (cost) |
| D8 | PostgreSQL or Azure SQL | PostgreSQL | Tech lead |
| D9 | Bicep or Terraform | Bicep | Tech lead |
| D10 | PSP | Stripe Terminal + Payments | Owner (rates) + tech lead (API fit) |
| D12 | Region | East US 2 | Tech lead |
| D13 | Team size and budget | 2–3 devs | Owner |
| D14 | Build or buy sales tax engine | Build | Owner + accountant |
| D15 | Card surcharge | None | Owner |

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
| 011 | Bicep + azd, GitHub Actions with OIDC | D9 |
| 012 | Topic naming, keys, partitions, retention | — |
| 013 | Sales tax model for New York | D14 |
| 014 | Cash handling, rounding and surcharges | D15 |
| 015 | Store settings and staff PINs live in Catalog **(spec choice, see T14/T17)** | — |
| 016 | Reports (Z report, sales tax) owned by Payments **(spec choice, see T27/T28)** | — |

## Acceptance criteria
1. A decision log (`docs/decisions.md`) lists D1–D16 with answer, date and decider; no item is open.
2. A10 assumptions table is confirmed or corrected in the plan README.
3. ADR-001 to ADR-016 exist in `docs/adr/` with status `Accepted`.
4. If any answer differs from the recommendation, the affected task specs are updated (see index decision-impact table) and the change is noted at the top of each changed spec.

## Tests
None (documentation task). PR review by owner and tech lead.

## Open points
- D10 depends on rate quotes the owner collects in T02. Allow ADR-009 to be the last one closed.
