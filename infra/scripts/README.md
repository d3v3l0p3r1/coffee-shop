---
tags:
  - type/folder
  - type/infra
aliases:
  - infra scripts
---

# infra/scripts

Scripts and one-off procedures that go with the Bicep in [[infra/README|infra]].

| File | Use |
|---|---|
| `pg-bootstrap.sql` | Creates the host's Entra role and grants on `coffeeshop`. The same statements run in the `job-coffeeshop-pg-bootstrap` job (`CoffeeShop.Host bootstrap-db`, see [[src/Host/CoffeeShop.Host/README\|Host]]); use the SQL only for manual recovery. |
| [[infra/scripts/reset-before-go-live\|reset-before-go-live.md]] | Data reset before the first sale (T35). |
| `setup-github-oidc.sh` | One-time: Entra app registration with federated credentials (no secrets) and the roles the Deploy workflow needs; prints the GitHub variables to set (T12). |
