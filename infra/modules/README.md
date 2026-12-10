---
tags:
  - type/folder
  - type/infra
aliases:
  - Bicep modules
---

# infra/modules

One Bicep module per building block of the `prod` environment, composed by `main.bicep`. What each one creates, sizes and costs: the table in [[infra/README|infra]].

`monitoring`, `network`, `identity`, `acr`, `eventhubs` (reads `../topics.json`), `postgres`, `keyvault`, `storage`, `containerapps-env`, `app` (a container app: the API host, and since T32 the POS and back-office PWA hosts, which scale on HTTP only), `job` (Container Apps jobs: `migrate`, `bootstrap-db`), `comms`, `budget`, `workbook` (the operations dashboard; layout in `workbook.json`, resource ids filled in by placeholders), `alerts` (alert rules, the `/health` availability test, the night-time processing rule; T31).

Rules: no secrets or keys (managed identities and RBAC only), role assignments live next to the resource they grant on, every name derives from the parameters in `main.bicepparam`. Check a change with `az bicep build -f infra/main.bicep` (warnings fail the lint) and `az deployment group what-if`.
