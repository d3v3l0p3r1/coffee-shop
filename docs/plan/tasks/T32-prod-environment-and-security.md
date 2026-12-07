# T32 · Production environment and security hardening

**Phase:** 4 · **Estimate:** L

## Goal
A production environment that is created from the same Bicep as Dev, sits behind Front Door with WAF and a custom domain, keeps the shop-critical apps warm during opening hours, and passes the security checklist before go-live.

## Plan refs
§9.1 (prod SKUs), §9.2 (networking, shop network), §9.4 (region), §10 (security table, OWASP, PCI), §14 (prod environment, manual approval), §16 (prod cost), D7, R6, R8, R9.

## Depends on
T11, T12, T31, T02 B6/B9.

## Scope
**In:** `prod.bicepparam`; `rg-coffeeshop-prod`; Front Door + WAF; custom domains and TLS; prod SKUs; minReplicas schedule; release workflow activation; security checklist; budgets.
**Out:** go-live itself (T35).

## Design

### Prod parameters (differences from Dev)
| Resource | Prod |
|---|---|
| Postgres | B2s (or B2ms after load test T33), 32 GB, backups **35 days** (Payments data), geo-redundant backup on, no HA (D7) |
| Event Hubs | Standard, 1 TU, auto-inflate to 2 |
| Container Apps | `CoffeeShop.Host`: `minReplicas=1` during opening hours (KEDA cron scaler from store opening hours − 30 min), `maxReplicas=1` until T40 adds a SignalR backplane; PWA static host `minReplicas=1` during opening hours |
| Log Analytics | daily cap 3 GB, retention 90 days |
| Budget | $300/month, alerts 50/80/100% |
| Front Door | Standard (Premium only if managed WAF rule sets are required — check pricing), routes: `pos.<domain>`, `admin.<domain>`, `api.<domain>` → `CoffeeShop.Host`; caching for `/api/catalog/menu` (max-age 30 s, vary by auth disabled only for anonymous menu in phase 2) and menu images (1 day) |
| WAF | Prevention mode, rate limit rule, geo filter (US only for admin) **(spec choice)**, bot protection if Premium |
| Host ingress | restricted to Front Door (`X-Azure-FDID` header check + service tag `AzureFrontDoor.Backend` IP restriction) |

### Security checklist (must be all green before T35)
- [ ] No secrets in repo (secret scanning clean), all secrets in Key Vault, managed identities everywhere.
- [ ] Event Hubs / Storage local auth disabled; Postgres private, Entra auth only.
- [ ] Container images scanned (Trivy / Defender for Cloud), no Critical.
- [ ] Dependabot and CodeQL with no open High/Critical.
- [ ] Endpoint × role policy matrix test passes (T14); default deny verified.
- [ ] Webhook signature verification and idempotency verified (T23).
- [ ] TLS 1.2+ everywhere, HSTS at Front Door.
- [ ] Personal data: only Loyalty schema (phase 2); logs contain no PII (log scrubbing test).
- [ ] No biometrics anywhere (§10, NYC rule).
- [ ] PCI: PSP SAQ type confirmed; no card data stored (T23 criterion 7).
- [ ] Shop network: POS/KDS on staff VLAN separate from guest Wi-Fi; 4G failover tested (T02 B6).
- [ ] Defender for Cloud basic recommendations reviewed.
- [ ] Break-glass admin account documented.

## Acceptance criteria
1. Prod created from Bicep with no manual steps (except DNS records); `what-if` reviewed.
2. A release tag promotes the same digests from Dev to Prod after manual approval (T12 `release.yml`), with migration jobs first.
3. `https://pos.<domain>` and `https://api.<domain>` serve through Front Door with valid TLS; direct calls to the host's ACA URL are refused.
4. Shop-critical apps have ≥ 1 warm replica during opening hours; first POS request after opening has no cold start (> 2 s).
5. Security checklist completed and signed by tech lead.
6. Prod monthly cost estimate within $130–$300, recorded.
