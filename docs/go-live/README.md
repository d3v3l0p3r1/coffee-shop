---
tags:
  - type/folder
  - type/docs
  - phase/4
  - status/open
aliases:
  - Go-live hardening
---

# Go-live hardening

How the one Azure environment from [[infra/README|T11]] is made ready to serve the shop (task [[docs/plan/tasks/T32-go-live-hardening|T32]], plan §9, §10, §14, §16). Everything below is either in the Bicep or a check to run once before go-live (T35). The security checklist the owner signs is [[docs/go-live/security-checklist|security checklist]]. Data retention and backups (T34): [[docs/go-live/data-retention|data retention]], with the monthly [[docs/go-live/restore-drills|restore drills]]. Back to [[docs/README|docs]].

## 1. Production settings (acceptance criterion 1)

All of these are in `infra/` already; the check is that Azure matches the Bicep: `az deployment group what-if -g rg-coffeeshop-prod -p infra/main.bicepparam` shows **no changes** (pass the live images, see [[infra/README|infra]]).

| Resource | Setting | Where |
|---|---|---|
| Postgres | B1ms (B2s only if the T33 load test needs it, +~$12), 32 GB, backups 35 days, geo-redundant backup off, no HA (D7), private access, Entra auth only | `modules/postgres.bicep` |
| Event Hubs | Standard, 1 TU, auto-inflate off, local auth off | `modules/eventhubs.bicep` |
| API host `ca-coffeeshop-host` | 1 replica from 30 min before opening to 30 min after closing (KEDA cron `scaleUpCron`/`scaleDownCron`, New York time), 0 at night, `maxReplicas=1` until T40, readiness probe on `/health` | `modules/app.bicep`, `main.bicepparam` |
| PWA hosts `ca-coffeeshop-pos`, `ca-coffeeshop-admin` | 0.25 vCPU / 0.5 GiB, HTTP scaling only (0 when idle), single revision, identity with AcrPull only | `main.bicep` |
| Log Analytics | daily cap 0.15 GB, retention 30 days, alert at 80% | `modules/monitoring.bicep` |
| Budget | $100/month, 50/80/100% actual and 100% forecast | `modules/budget.bicep` |

The cron uses fixed hours from `main.bicepparam` (06:30 to 21:30). When the shop's hours change, change both crons there and deploy; the night mute of the alerts follows them.

## 2. Domains and TLS (criterion 3)

Three origins, all with free managed certificates:

| Name | App | Serves |
|---|---|---|
| `app.<domain>` | `ca-coffeeshop-host` | the API, SignalR hubs (`/hubs/orders`, `/hubs/kds`), webhooks |
| `pos.<domain>` | `ca-coffeeshop-pos` | the counter POS and the barista display (KDS) PWA |
| `admin.<domain>` | `ca-coffeeshop-admin` | the back office PWA |

The task text asked for one host name for everything. The PWAs were built as separate static hosts (T20, T22) and the Entra SPA registrations (T14) and CORS (T15) already expect their own origins, so they are deployed as two small container apps instead of being merged into the API host. They scale to zero and cost cents a month. Moving them under one host later is possible but needs path-based Blazor bases.

Steps (each name once):
1. `export COFFEESHOP_DOMAIN=app.<domain> COFFEESHOP_POS_DOMAIN=pos.<domain> COFFEESHOP_ADMIN_DOMAIN=admin.<domain>` and deploy: the names are bound without certificates and certificates are requested.
2. At the registrar: `CNAME app → <hostFqdn>`, `CNAME pos → <posFqdn>`, `CNAME admin → <adminFqdn>` and the `TXT asuid.<name>` records with the verification ids from the deployment outputs.
3. When the three certificates show *Succeeded*, deploy again with `COFFEESHOP_BIND_CERTIFICATE=true`.
4. Run `infra/entra/setup-entra.sh https://pos.<domain> https://admin.<domain>` (redirect URIs) and export `COFFEESHOP_ENTRA_POS_CLIENT_ID` and `COFFEESHOP_ENTRA_ADMIN_CLIENT_ID` from its output before the next deploy. The API's CORS list is set from the PWA names automatically.

HTTPS only: ingress `allowInsecure=false`, so plain HTTP gets a redirect to HTTPS and never content; The ingress is expected to refuse TLS below 1.2; `check-edge.sh` verifies it. Container Apps cannot close port 80 entirely; HSTS makes browsers stop using it.

## 3. Warm during opening hours (criterion 4)

The cron rule starts the API replica 30 minutes before opening, and the readiness probe keeps traffic away until Postgres, Kafka and the menu replicas are ready, so the first POS request does not pay for a cold start. Check on the first morning: open the POS at opening time and time the menu load (browser dev tools, or `curl -w '%{time_total}' https://app.<domain>/health`): it must answer in under 2 s.

## 4. Approval-gated releases (criterion 2)

Set the repository variable `GO_LIVE=true` and give the GitHub environment `prod` the owner as required reviewer (Settings → Environments → prod → Required reviewers). From then on the Deploy workflow builds, migrates and starts a candidate revision on its own, and waits for the owner's approval before moving traffic and updating the PWAs. Approve outside opening hours. Check once with a harmless merge (a comment change outside `docs/`).

## 5. Protections instead of a WAF (criterion 5)

There is no Front Door or WAF at launch (D13, ~$35/month later). In its place:

| Protection | Where |
|---|---|
| Rate limits: 600/min per signed-in account, 10/min PIN sign-ins per device, 120/min anonymous per IP; 429 with `Retry-After` | `src/Host/CoffeeShop.Host/ApiSurface.cs` (T15) |
| Body limits (256 KB default, 1 MB webhooks, 5 MB images), CORS for the two PWA origins only, internal headers stripped | `ApiSurface.cs` |
| HSTS (1 year), `nosniff`, `no-referrer`, no framing (`X-Frame-Options: DENY`, CSP `frame-ancestors 'none'`), `Permissions-Policy`, no `Server` header, on the API and both PWA hosts | `SecurityHeaders.cs` in [[src/ServiceDefaults/CoffeeShop.ServiceDefaults/README\|ServiceDefaults]] |
| Default deny: every endpoint needs a signed-in caller with a role unless it says otherwise | T14, `PolicyMatrixTests` |
| Alert on spikes of 401/403/429 | `alert-coffeeshop-auth-spike` ([[docs/runbooks/README\|runbooks]]) |
| Dependency and image scanning | Dependabot, `deps` and `codeql` checks (T10), Trivy on every image in Deploy (T12) |

Scripted check, from any machine with `curl` (run `--burst` outside opening hours: it locks the caller's IP out for a minute):

```bash
infra/scripts/check-edge.sh app.<domain> pos.<domain> admin.<domain> --burst
```

It checks HTTPS and the HTTP redirect, TLS 1.0/1.1 refused and 1.2 accepted, HSTS and the security headers on all three hosts, `client-config.json` not cached, default deny, CORS (the two PWA origins allowed, another refused) and the anonymous rate limit. Keep its output as evidence for the checklist.

## 6. Cost (criterion 7)

Estimate at launch (list prices, East US 2; details in [[infra/README|infra]]): about **$72–85 a month**. That is about $61–69 for the T11 resources, $10–15 for the T31 alerts and availability test, and $1–2 for the two PWA apps. Record the actual figure of the first full month from Cost Management → Cost analysis (group by service) in the table below; the $100 budget alerts at 50/80/100%.

| Month | Actual | Note |
|---|---|---|
| | | |
