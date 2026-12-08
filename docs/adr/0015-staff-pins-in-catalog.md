---
tags:
  - type/docs
  - docs/adr
  - status/accepted
aliases:
  - ADR-015
---

# ADR-015: Store settings and staff PIN profiles live in the Catalog module

Status: accepted (owner, 7 Dec 2026). Tasks: [[docs/plan/tasks/T14-staff-identity-and-roles|T14]], [[docs/plan/tasks/T17-store-settings-and-tax-config|T17]].

## Context

Cashiers and baristas switch user on a shared tablet with a PIN; every API needs the staff member, role and store. Staff profiles, PINs and store settings are small, change rarely and are read by the POS bootstrap together with the menu. A separate Identity or Store module would add a schema, a consumer group and an outbox for a few tables, and one more piece for a solo developer to run (D13).

## Decision

- Staff profiles (`catalog.staff`) and, from T17, store settings live in the **Catalog** module and its schema.
- PINs: 4–6 digits, PBKDF2-HMAC-SHA256 with 600,000 iterations and a 16-byte salt; 5 wrong PINs lock the profile for 5 minutes; only a Manager resets a PIN.
- A correct PIN returns a **staff session token** (JWT RS256, ≤ 12 h) signed with a Key Vault key; the client sends it as `X-Staff-Token` next to the device's Entra token. Token validation and policies are a building block (`CoffeeShop.Security`), not Catalog code, so every module and every future service validates the same way.
- Admin changes are written to a per-module `audit_log` in the same transaction (`[Audited]` entities).

## Consequences

- Catalog is the only issuer of staff tokens. When Catalog is extracted (T44), other services validate tokens from its JWKS (`/api/catalog/.well-known/staff-jwks.json`).
- If staff management grows (scheduling, payroll), it moves to its own module with a new ADR; the token format and headers stay.
- Entra holds only accounts that need it (managers, owners, devices); cashiers and baristas need no Entra licence.
