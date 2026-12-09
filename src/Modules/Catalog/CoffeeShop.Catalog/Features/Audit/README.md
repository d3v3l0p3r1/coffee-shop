---
tags:
  - type/feature
  - module/catalog
  - status/final
  - phase/mvp
aliases:
  - Catalog audit API
---

# Catalog · Audit

Read API of Catalog's audit log (`catalog.audit_log`, written by the Persistence building block on every admin change) for the back office's audit page (task [[docs/plan/tasks/T22-back-office-admin-mvp|T22]]). Part of [[src/Modules/Catalog/README|Catalog]].

| File | Role |
|---|---|
| `AuditEndpoints.cs` | `GET /api/catalog/admin/audit` (Owner): filters `entity`, `entityId`, `actor` (user id), `from`, `to`; newest first, 50 per page; `cursor` = the last id of the previous page (UUIDv7, so id order is time order) → `{ items: [{ id, at, action, entity, entityId, actorId, actorRole, approvedBy, before, after }], nextCursor }` |

Tests: `AuditApiTests` (filters and paging, Owner only).
