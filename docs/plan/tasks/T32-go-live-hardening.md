# T32 · Go-live hardening of the Azure environment

**Phase:** 4 · **Estimate:** M

## Goal
The one Azure environment from T11 is made ready to serve the shop: production settings checked, custom domain and TLS, warm during opening hours, approval-gated releases on, cost under $100/month, and the security checklist green before go-live. There is no separate production build-out and no Front Door at launch (D13, plan §16).

## Plan refs
§9 (resources, networking), §10 (security, OWASP, PCI), §14 (approval-gated traffic switch), §16 (cost and trade-offs), D7, D13, R6, R8, R9.

## Depends on
T11, T12, T31, T02 B6/B9.

## Scope
**In:** production settings review; custom domains `app.<domain>` (POS, KDS, admin and API on one host) with managed certificates; scale schedule check; `GO_LIVE=true` approval gate (T12); host-level protections that replace a WAF; security checklist; budget check.
**Out:** go-live itself (T35); Front Door/WAF (later, when the budget allows: ~$35/month).

## Design

### Production settings (check, not new resources)
| Resource | Setting |
|---|---|
| Postgres | B1ms (B2s if the T33 load test needs it, +~$12), 32 GB, backups **35 days** (Payments data), geo-redundant backup off at launch (cost; revisit), no HA (D7) |
| Event Hubs | Standard, 1 TU, auto-inflate off |
| Container Apps | `CoffeeShop.Host` 1 replica from 30 min before opening to 30 min after closing (cron rule from store opening hours), 0 at night; `maxReplicas=1` until T40 |
| Log Analytics | daily cap 0.15 GB (inside the 5 GB/month free allowance), retention 30 days |
| Budget | **$100/month**, alerts 50/80/100% + forecast |

### Protections instead of a WAF (no Front Door at launch)
- Host rate limits (T15) on all routes, stricter on PIN sessions and anonymous routes.
- Request size limits, strict CORS, security headers incl. **HSTS** set by the host.
- ACA ingress: HTTPS only, `allowInsecure=false`, TLS 1.2+; admin routes restricted by role (no IP filter, because staff may use mobile data).
- Dependency and container scanning (T10, T12).
- Logged and alerted 401/403/429 spikes (T31).

### Security checklist (must be all green before T35)
- [ ] No secrets in repo (secret scanning clean), all secrets in Key Vault, managed identities everywhere.
- [ ] Event Hubs / Storage local auth disabled; Postgres private, Entra auth only.
- [ ] Container images scanned (Trivy / Defender for Cloud), no Critical.
- [ ] Dependabot and CodeQL with no open High/Critical.
- [ ] Endpoint × role policy matrix test passes (T14); default deny verified.
- [ ] Webhook signature verification and idempotency verified (T23).
- [ ] TLS 1.2+ everywhere, HSTS set by the host, HTTP disabled on ingress.
- [ ] Personal data: only Loyalty schema (phase 2); logs contain no PII (log scrubbing test).
- [ ] No biometrics anywhere (§10, NYC rule).
- [ ] PCI: PSP SAQ type confirmed; no card data stored (T23 criterion 7).
- [ ] Shop network: POS/KDS on staff VLAN separate from guest Wi-Fi; 4G failover tested (T02 B6).
- [ ] Defender for Cloud free (foundational CSPM) recommendations reviewed; paid plans off (cost).
- [ ] Break-glass admin account documented.

## Acceptance criteria
1. All production settings in the table above verified (`what-if` shows no drift).
2. With `GO_LIVE=true`, a merge creates a candidate revision and traffic moves only after the owner approves (T12).
3. `https://app.<domain>` serves POS, KDS, admin and API with a valid managed certificate; HTTP is refused.
4. The host has a warm replica during opening hours; the first POS request after opening answers in < 2 s.
5. Rate limits, HSTS and security headers verified with a scripted check.
6. Security checklist completed and signed by the owner.
7. Actual Azure cost of the last full month (Cost Management) is < $100; the estimate is recorded.
