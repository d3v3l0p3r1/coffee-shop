# Security checklist before go-live

Every line must be green before the pilot (T35); the owner signs at the bottom (T32 acceptance criterion 6). Each item says how to check it and where the evidence is. Items that need the Azure environment, the shop or the owner are open until done on the real thing. Plan §10, [[docs/go-live/README|go-live hardening]].

| # | Item | How to check | Status |
|---|---|---|---|
| 1 | No secrets in the repository; all secrets in Key Vault; managed identities everywhere | GitHub → Security → Secret scanning: no open alerts. `infra/` has no keys or passwords (Postgres, Event Hubs, Storage use Entra; the PSP keys are Key Vault secrets `Psp--*`). The only secure deploy parameter is the Teams webhook URL, read from the environment. | ☐ |
| 2 | Event Hubs and Storage local auth off; Postgres private, Entra auth only | `az eventhubs namespace show … --query disableLocalAuth` = true; `az storage account show … --query allowSharedKeyAccess` = false; `az postgres flexible-server show … --query "{net:network.publicNetworkAccess, pw:authConfig.passwordAuth}"` = Disabled/Disabled. All set in the Bicep; `what-if` shows no drift. | ☐ |
| 3 | Container images scanned, no Critical | The Deploy workflow's Trivy step on the host, POS and admin images (fails on fixable Critical). Defender for Cloud container scanning is a paid plan, off. | ☐ |
| 4 | Dependabot and CodeQL: no open High/Critical | GitHub → Security → Dependabot alerts and Code scanning. The PR `deps` check fails on vulnerable packages. | ☐ |
| 5 | Endpoint × role policy matrix passes; default deny | `PolicyMatrixTests` (every endpoint × every caller) and `ApiSurfaceTests` (401 without a token, routes per module) are green in CI. | ☐ |
| 6 | Webhook signatures and idempotency | `ProviderTests` (Stripe signatures) and `CardPaymentTests` / `RefundTests` (a replayed webhook changes nothing, idempotency keys); in Stripe test mode: a webhook with a wrong secret answers 400. | ☐ |
| 7 | TLS 1.2+ everywhere, HSTS from the host, no HTTP content | `infra/scripts/check-edge.sh app.<domain> pos.<domain> admin.<domain>`: all PASS (output attached). Postgres requires TLS (`Ssl Mode=Require`); Event Hubs TLS 1.2 minimum (Bicep). | ☐ |
| 8 | Personal data only in the Loyalty schema (phase 2); no PII in logs | Receipt e-mail addresses are never stored or logged (`ReceiptTests` checks the logs). Events carry `customerId`, not names; `PersonalDataTests` (contract tests) and the end-to-end scan `LoyaltyScenarioTests` (no customer name, email or phone outside `loyalty`, on any topic or in the host log) enforce it. Spot-check `AppTraces` for e-mail addresses: `AppTraces \| where Message matches regex @"[\w.+-]+@[\w-]+\.\w+"` returns nothing. | ☐ |
| 9 | No biometrics anywhere (NYC rule) | No face or fingerprint sign-in on POS devices or in Entra (staff use PINs and device accounts). Check the tablets' settings. | ☐ |
| 10 | PCI: SAQ type confirmed with Stripe; no card data stored | Card data stays in the Stripe readers; we keep the PSP reference, brand and last 4 only (T23). Owner confirms the SAQ type with Stripe (likely SAQ B-IP or P2PE). | ☐ |
| 11 | Shop network: POS/KDS on a staff VLAN separate from guest Wi-Fi; 4G failover tested | At the shop (T02 B6): tablets and readers on the staff network; unplug the line and see the router switch to 4G ([[docs/runbooks/internet-down-at-shop\|runbook]]). | ☐ |
| 12 | Defender for Cloud free recommendations reviewed; paid plans off | Portal → Defender for Cloud → Recommendations (foundational CSPM is free): fix or note each High. Environment settings → Defender plans: all Off (cost). | ☐ |
| 13 | Break-glass admin account documented | Below. | ☐ |
| 14 | Rate limits, security headers, CORS verified | `check-edge.sh … --burst` (outside opening hours): all PASS. | ☐ |
| 15 | Alerts reach e-mail, SMS and Teams | One deliberate fault from the [[docs/runbooks/README\|runbooks]] table, outside opening hours or with the quiet rule off. | ☐ |

## Break-glass account

One cloud-only Entra account for when normal sign-in fails (MFA device lost, Conditional Access mistake, the owner's account locked):

- Name: `breakglass@<tenant>.onmicrosoft.com` (not on the shop's own domain, so a DNS or federation problem cannot lock it out).
- Roles: Global Administrator and Owner on the subscription. Not used for daily work.
- Credentials: a long random password plus a FIDO2 security key, kept in a sealed envelope in the safe, with a second key off-site with the owner. Excluded from Conditional Access policies that could block it.
- Monitored: an alert on every sign-in of this account (Entra → Monitoring → Diagnostic settings to Log Analytics, or an e-mail rule in Entra ID Protection).
- Test sign-in twice a year; change the password after every use.

## Sign-off

| | Name | Date | Signature |
|---|---|---|---|
| Owner | | | |
| Developer | | | |
