---
tags:
  - type/feature
  - module/payments
  - status/final
  - phase/mvp
aliases:
  - Sales tax report
  - ST-100
---

# Payments · Sales tax report

The quarterly NY sales tax figures for the accountant's ST-100 return (task [[docs/plan/tasks/T28-quarterly-sales-tax-report|T28]]), summed from the closed Z reports of [[src/Modules/Payments/CoffeeShop.Payments/Features/DayClose/README|Day close]], so they tie to the days exactly. Part of [[src/Modules/Payments/README|Payments]].

| File | Role |
|---|---|
| `SalesTaxReport.cs` | `SalesTaxReport` (period, jurisdiction, days closed and not closed, gross, discounts, net, taxable, exempt and exempt by tax category, tax collected, tax refunded, refunded sales, net tax due, warnings, one row per closed day); `SalesTaxSignoff` (`sales_tax_signoffs`, audited: the accountant's review note with the figures as signed) |
| `SalesTaxReportBuilder.cs` | pure: `Build` from the Z reports in force, `Csv`, `QuarterOf` |
| `SalesTaxEndpoints.cs` | API below |
| `SalesTaxPdf.cs` | the report as an A4 PDF, the same figures as the CSV |

## Rules

- Only **closed** days count, with their Z report in force (a reopened version is ignored). Days of the period up to today that are not closed are listed and warned about; a period not over yet is warned about too.
- Exempt sales by tax category come from the Z report's `sales.byCategory` (T28); days closed before it have none and show as `Uncategorized`.
- Net tax due = Σ (tax collected − tax refunded) of the days.
- Periods: NY quarters Mar–May, Jun–Aug, Sep–Nov, Dec–Feb (the accountant to confirm); any `from`/`to` up to 366 days works.
- Warning at 80 % of `Payments:SalesTaxMonthlyThreshold` (300,000 taxable sales a quarter, where NY moves a vendor to monthly filing), and above it.
- The jurisdiction code is the store's tax jurisdiction from Catalog (`StoreSettingsChanged.TaxJurisdiction`, e.g. `NY-NYC`).

## API

| Method and path | Role | Notes |
|---|---|---|
| `GET /api/payments/reports/sales-tax?from=&to=&format=json\|csv\|pdf` | Manager | default: the current quarter. CSV: UTF-8 with BOM, CRLF, a `line,value` summary then a row per closed day |
| `GET /api/payments/reports/sales-tax/signoffs?from=&to=` | Manager | reviews overlapping the period, newest first |
| `POST /api/payments/reports/sales-tax/signoffs` `{ from, to, note }` | Owner | records the accountant's review with the taxable sales and net tax due as they are now |

## Open points

- The accountant still has to confirm the period dates and review one pilot period (acceptance 4, recorded in `docs/decisions.md`).
- One store, one jurisdiction; a second store gets its own report.
