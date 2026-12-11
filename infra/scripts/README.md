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
| `create-staff-token-key.sh` | One-time, safe to re-run: RSA 2048 key `staff-token-signing` that signs staff session tokens, rotated every 180 days (T14). |
| `restore-module.sh` | T34: `restore-module.sh <module> <restored server> [<restore time UTC>] [--apply]` starts the migrate job with `restore-module` (same image, identity and settings), to copy one module's schema back from a PITR-restored server; without `--apply` a dry run. See [[docs/runbooks/postgres-pitr-restore\|PITR runbook]]. |
| `check-edge.sh` | T32: `check-edge.sh app.<domain> pos.<domain> admin.<domain> [--burst]` checks HTTPS only, TLS 1.2+, HSTS and security headers, uncached `client-config.json`, default deny, CORS and (with `--burst`) the anonymous rate limit; prints PASS/FAIL per check. See [[docs/go-live/README\|go-live]]. |
| `setup-github-oidc.sh` | One-time: Entra app registration with federated credentials (no secrets) and the roles the Deploy workflow needs; prints the GitHub variables to set (T12). |
