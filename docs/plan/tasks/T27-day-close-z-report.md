# T27 · Day close (Z report), cash reconciliation and tips export

**Phase:** 3 · **Estimate:** M

## Goal
At the end of each business day a manager counts the drawer and closes the day; the system produces an immutable Z report (sales, tax, payments by method, tips per staff, refunds, cash variance) that reconciles with the PSP, plus a tips export for payroll.

## Plan refs
§4.2 (end-of-day Z report, cash drawer reconciliation), §10.1 tips (card and cash tips per shift, export to payroll; no tip split logic), §15 phase 3 exit ("card and cash sales reconcile with PSP report"), ADR-016 (reports in Payments, design choice).

## Depends on
T23, T24, T25, T26, T02 B3 (tip policy) and B7 (payroll import format).

## Scope
**In:** business day boundaries; Z report computation and storage; drawer close integration; PSP reconciliation; tips export CSV; POS and admin screens.
**Out:** quarterly tax report (T28); analytics (T39).

## Design

### Business day
From `business_day_starts_at` (04:00 local) to the next day 04:00, in the store time zone. All orders/payments/refunds carry `business_date` (computed at creation).

### Z report content (`day_closes` table, document jsonb, immutable)
| Section | Figures |
|---|---|
| Sales | orders count, gross sales (Σ line gross), discounts, net sales, taxable sales, exempt sales, tax collected (from order snapshots of **paid** orders) |
| Payments | card total, cash total (collected), cash rounding total, count per method |
| Tips | card tips, cash tips, **per staff** (staff id + display name from `ICatalogQueries.GetStaffRosterAsync` in `CoffeeShop.Catalog.Contracts`) |
| Refunds | count, amount, tax refunded, by method |
| Cancellations | cancelled unpaid orders count, cancelled paid orders count |
| Cash drawer | per session: opening float, cash sales, cash refunds, paid in/out, expected, counted, variance |
| PSP | card total per our records vs PSP balance transactions for the same window; difference and list of unmatched payments |
| Net tax due for the day | tax collected − tax refunded |

### API (`/api/payments/...`)
| Method | Path | Role |
|---|---|---|
| GET | `/day-closes/preview?businessDate=` | Manager | live figures (X report) |
| POST | `/day-closes` `{ businessDate }` | Manager | requires all drawer sessions of that day closed and no `Processing` payments; stores the Z report, status `Closed` |
| POST | `/day-closes/{id}/reopen` | Owner | marks superseded; a new close creates version 2 (history kept) |
| GET | `/day-closes?from=&to=`, `/day-closes/{id}`, `/day-closes/{id}.pdf` | Manager |
| GET | `/exports/tips?from=&to=&format=csv` | Manager | columns: `business_date, staff_id, staff_name, card_tips, cash_tips, orders_count` (adjust to payroll SaaS import format, T02 B7) |

### PSP reconciliation
`IPaymentProvider.ListSettledTransactionsAsync(from, to)` (Stripe balance transactions / charges for the window); match by `psp_reference`. Differences shown in the report and alerting if > $0.00 for card totals.

## Acceptance criteria
1. For a seeded day (card, cash with rounding, tips, a partial refund, a cancelled paid order), every Z figure matches a hand-calculated expected report (golden test).
2. A closed day is immutable; reopen by Owner creates a new version and keeps the old one.
3. Close is refused while a drawer is open or a payment is processing (409 with reasons).
4. Card total matches the PSP test-mode report for the same day; a forced mismatch is listed.
5. Tips CSV opens in Excel and matches per-staff totals in the Z report.

## Tests
Golden-file test of the Z report; integration tests for close/reopen rules and the CSV export.
