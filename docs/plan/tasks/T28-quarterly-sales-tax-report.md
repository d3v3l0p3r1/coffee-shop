# T28 · Quarterly NY sales tax report (ST-100 support)

**Phase:** 3 · **Estimate:** S–M

## Goal
At the end of each sales tax period the owner exports a report with gross sales, taxable sales, exempt sales and tax collected (net of refunds) that the accountant can use for the NY ST-100 quarterly return, and that ties exactly to the daily Z reports.

## Plan refs
§10.1 (quarterly filing ST-100 while taxable receipts < $300,000 per quarter; records 3+ years, keep 7), §4.2, §15 phase 3 exit ("accountant signs off tax report"), R2.

## Depends on
T27 (Z reports), T17 (jurisdiction), T02 B2.

## Scope
**In:** report computation over a date range, CSV and PDF export, admin page, threshold warning.
**Out:** filing the return (accountant).

## Design
- Periods: NY quarterly sales tax periods are **Mar 1–May 31, Jun 1–Aug 31, Sep 1–Nov 30, Dec 1–Feb 28/29** (accountant to confirm). The API also accepts any `from`/`to` range.
- `GET /api/payments/reports/sales-tax?from=&to=&format=json|csv|pdf` (Owner, Manager read).
- Figures per jurisdiction (`NY-NYC` for the first shop): gross sales, discounts, net sales, taxable sales, exempt sales (by tax category), tax collected, tax refunded, **net tax due**, number of days closed vs days in period. Jurisdiction reporting code from store settings (accountant provides).
- Built only from **closed** Z reports (latest version per day); days not closed are listed as a warning.
- Warning when taxable receipts in the period approach $300,000 (filing frequency changes to monthly, §10.1).
- Admin page in T22: period picker, preview table, download buttons, accountant sign-off note field.

## Acceptance criteria
1. Report totals equal the sum of the period's Z reports exactly (property test over random seeded data).
2. Exempt sales broken down by tax category; tax refunded subtracted.
3. CSV and PDF exports contain the same numbers.
4. The accountant reviews one pilot-period report and signs off (phase 3 exit, recorded in `docs/decisions.md`).

## Tests
Integration with seeded Z reports; golden CSV.
