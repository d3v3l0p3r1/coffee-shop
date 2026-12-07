# T02 · Business and legal prerequisites (go-live blockers)

**Phase:** 0 (start week 1, finishes before go-live) · **Owner:** owner, with tech lead support · **Estimate:** calendar time, little dev effort

## Goal
All non-software items that block the first sale are started in week 1 and finished before the pilot: tax registration, accountant and lawyer reviews, PSP merchant account, and hardware.

## Plan refs
§10.1 (sales tax, cash law, surcharges, tips, PSP choice), §15 phase 0 and "critical path", §9.2 (shop network), R2, R7.

## Depends on
None. Feeds T01 (D10, D14, D15), T17 (tax categories), T23 (PSP account), T27 (tip policy), T35 (go-live).

## Scope
**In:** the checklist below.
**Out:** any code.

## Design — checklist

| # | Item | Output that developers need | Needed by |
|---|---|---|---|
| B1 | Apply for NY **Certificate of Authority** (sales tax registration) | Certificate number → store settings (T17), receipt footer if the accountant advises (T26) | T35 go-live |
| B2 | **Accountant review** of tax categories and rules: `PreparedFoodAndDrink`, `PackagedGroceryFood`, combos, dine-in vs to-go, rounding method, record retention | Signed-off rule table (category × consumption mode → taxable?), rounding method, retention period | T17, T18 |
| B3 | **Employment lawyer review** of tip policy (pooling, card fee deductions, payout timing) | Written policy. Until it exists the software only records and reports tips. | T27 |
| B4 | **PSP**: get rate quotes (Stripe, Adyen, Square), sign merchant agreement, get test + live API keys | Test keys (Key Vault) for building and testing, live keys before go-live; confirmation that terminals support API control, on-terminal tipping, offline / store-and-forward mode | T23, T30 |
| B5 | **Hardware**: POS tablets (2), KDS screen(s) (1–2), PSP card readers (1–2, e.g. Stripe Reader S700/S710 or WisePOS E — confirm with PSP), receipt printer (network/ESC-POS), cash drawer, label printer (optional) | Models list → T20 (print integration), T26 (receipt printing) | T20 |
| B6 | **Shop network**: staff VLAN / Wi-Fi separate from guest Wi-Fi; **4G/5G backup router (required at launch: it replaces the offline POS in MVP)** | Network diagram, IP/hostnames of printers; failover tested | T31, T35 |
| B7 | Payroll / scheduling SaaS choice (buy, not build) | Import format for tip export (CSV columns) | T27 |
| B8 | Entra tenant and Azure subscription(s) owned by the business; billing set up; budgets | Tenant id, subscription ids | T11 |
| B9 | Domain name and DNS access | Domain for the host (`app.<domain>`, custom domain on Container Apps) | T32 |
| B10 | Privacy notice and NY SHIELD Act security program outline; breach-notification contact | Text for customer app (phase 2) and runbook | T31, T36 |

## Acceptance criteria
1. B1–B10 each have an owner and target date in a shared tracker in week 1.
2. B2 output (tax rule table) is written into T17's "Tax rules" section and signed off by the accountant before T18 starts its tax code (blocking for T18 tax rules only).
3. B4 test API keys are stored in Key Vault before T23 starts.
4. B5 hardware is on site, or a loaner is available, before T20 UI testing on tablets.
5. B1 certificate is received before T35 go-live (blocking go-live).

## Tests
None.

## Open points
- Merchant onboarding can take weeks: start B4 on day 1.
