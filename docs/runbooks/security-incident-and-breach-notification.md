# Runbook: security incident and breach notification (NY SHIELD Act)

**When:** anything that suggests someone got data or access they should not have: a leaked key or password, a lost or stolen POS tablet that was signed in, unknown sign-ins in Entra ID, unexpected Azure resources or role assignments, a GitHub secret-scanning alert, a report from a customer, staff member or researcher.

> This is the technical procedure, not legal advice. **Call the lawyer early** (contacts below). New York's law (General Business Law § 899-aa, as amended in December 2024) requires notice to affected New York residents **no later than 30 days after the breach is discovered**, and notice to the state agencies listed below.

## What data we hold (what could be breached)

| Data | Where | Notifiable "private information" in NY? |
|---|---|---|
| Card numbers | **Nowhere**: Stripe readers only (PCI) | A Stripe-side breach is Stripe's to notify |
| Loyalty members: name, e-mail, phone, consent flags | Postgres schema `loyalty` | Not by itself; it is if combined with a password or security question, or with an account number and access code |
| Receipt e-mail addresses | Never stored (T26) | |
| Staff: Entra accounts, PINs (hashed) | Entra ID, `catalog` schema | User name / e-mail with password is private information |
| Payroll tips export (CSV) | Downloaded by managers | Names and amounts; no SSNs |

## 1. Assess (first hour)

1. Write down: what was seen, when, by whom. Start an incident note (time-stamped) and keep adding to it.
2. Severity: is it still going on? Which data and which systems? How many people could be affected, and are they New York residents?
3. Preserve evidence before changing things: export Entra sign-in logs, Azure Activity Log for `rg-coffeeshop-prod`, Application Insights logs for the period (`AppRequests`, `AppTraces`), GitHub audit log. Log Analytics keeps only 30 days: export what you need now.

## 2. Contain

- **Leaked PSP key:** [[docs/runbooks/rotate-psp-key|rotate PSP key]] with immediate expiry.
- **Lost or stolen POS device:** Entra admin center → the device's shop account → *Revoke sessions* and reset its password (`infra/entra/add-device.sh` for a replacement). Staff PINs on that device: change them.
- **Compromised staff account:** disable it in Entra, revoke sessions, remove app roles (`infra/entra/assign-role.sh`); staff tokens expire within 12 h; to cut every staff session at once, rotate the signing key (`az keyvault key rotate --vault-name <vault> -n staff-token-signing`) and disable the old version (`az keyvault key set-attributes … --version <old> --enabled false`), since the host accepts every enabled version.
- **Unknown Azure access:** remove the role assignment, check `az role assignment list -g rg-coffeeshop-prod`, rotate the GitHub OIDC federated credential if the deploy identity is involved.
- **Data exposed through the API:** roll back the release ([[docs/runbooks/rollback|rollback]]) or turn the affected module off (`Modules:<Name>:Enabled=false`).

## 3. Decide on notification (with the lawyer)

A breach is unauthorized access to or acquisition of private information. If notification is required:

| Who | When | How |
|---|---|---|
| Affected New York residents | No later than **30 days** after discovery (a delay only for law enforcement's legitimate needs) | E-mail or letter: what happened, what information, what we did, contact details, how to protect themselves |
| NY Attorney General, NY Department of State, NY Division of State Police | At the same time: timing, content, distribution of the notices and approximate number of people | NY AG's online breach reporting form, which reaches all three |
| NY Department of Financial Services | Since December 2024, also notified | DFS portal |
| Consumer reporting agencies (Equifax, Experian, TransUnion) | If **more than 5,000** New York residents are notified at once | Letter |
| Stripe | Any incident that touches payments or the Stripe account | Stripe support |
| Residents of other states | Their state laws apply (online customers): ask the lawyer | |

Keep a copy of every notice and the list of who was notified.

## 4. Recover and learn

1. Fix the cause, deploy, check that the fix holds.
2. Review the SHIELD Act security program (T02 B10): what control failed, what changes.
3. Write the incident summary: timeline, data, people affected, notices sent, changes made. Keep it for at least 5 years.

## Rollback

Containment steps are reversible (re-enable an account, restore a role) once the investigation clears them; notifications are not, so decide them with the lawyer.

## Who to call

Owner immediately; the lawyer (breach counsel, from T02 B10) within the first day; the on-call developer for containment. See [[docs/runbooks/README#Who to call|contacts]].
