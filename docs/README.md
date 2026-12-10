---
tags:
  - type/folder
  - type/docs
aliases:
  - docs
---

# docs

Plan, task specs, decisions and operational docs. Back to [[CLAUDE|agent guide]].

| Path | Note | What |
|---|---|---|
| `plan/README.md` | [[docs/plan/README\|Project plan]] | v0.4 architecture plan, 20 sections; section numbers like "§7.4" in code and specs point here |
| `plan/tasks/` | [[docs/plan/tasks/README\|Task index]] | 44 ordered task specs (T01–T44) + [[docs/plan/tasks/00-conventions\|00-conventions]] |
| `decisions.md` | [[docs/decisions\|Decision log]] | closed decisions D1–D16 and assumptions A1–A10 |
| `routes.md` | [[docs/routes\|Route table]] | every public path, its owner and access; the YARP map for T44 |
| `adr/` | [[docs/adr/README\|ADRs]] | architecture decision records (T01) |
| `diagrams/` | [[docs/diagrams/README\|Diagrams]] | Mermaid diagrams |
| `runbooks/` | [[docs/runbooks/README\|Runbooks]] | operational procedures, alerts (T31) |
| `go-live/` | [[docs/go-live/README\|Go-live hardening]] | production settings, domains, approval gate, WAF stand-ins, cost, and the [[docs/go-live/security-checklist\|security checklist]] (T32) |
| `ux/` | [[docs/ux/README\|UX]] | POS and KDS wireframes (T03) |
| `assets/` | [[docs/assets/README\|Assets]] | images, including the project icon in `assets/brand/` |

For an agent starting a task: read the task spec, [[docs/plan/tasks/00-conventions|00-conventions]] and only the plan sections the spec lists under "Plan refs". The plan is long; do not read it whole.
