---
tags:
  - type/feature
  - module/payments
  - status/final
  - phase/mvp
aliases:
  - Day close
  - Z report
---

# Payments · Day close

End of the business day (task [[docs/plan/tasks/T27-day-close-z-report|T27]], ADR-016: reports live in Payments): the live X report, the Z report kept as it was at close, the card total checked against the PSP, and the tips export for payroll. Part of [[src/Modules/Payments/README|Payments]].

| File | Role |
|---|---|
| `DayClose.cs` | `day_closes` (audited, store-scoped): business date, `Version`, `Status` (`Closed`, `Superseded`), the Z report (jsonb, never changed), who closed and when, who reopened, when and why |
| `ZReport.cs` | the report: sales, payments per method, tips per staff, refunds, cancellations, drawers, PSP check, net tax due |
| `ZReportBuilder.cs` | pure arithmetic: `Build` (from `ZReportInput`) and `Reconcile` (card payments against PSP charges) |
| `DayCloseService.cs` | loads a day, reads staff names from Catalog (`ICatalogQueries`, optional), checks the PSP, lists what blocks the close; `IsClosedAsync`, `TipsAsync` |
| `DayCloseEndpoints.cs` | API below; `Quote` for CSV values |
| `ZReportPdf.cs` | the Z report as an A4 PDF (QuestPDF) |

## What counts on a day

The business day runs from `business_day_starts_at` (04:00) local time to the next day's, in the store's time zone (`StoreReplica.Window`).

- **Sales**: the orders whose business date is the day (a paper slip moves its order to the day it was sold) and that have a succeeded payment. A paid order cancelled later is still a sale; its refund is in Refunds. Gross = Σ line gross, net = taxable + exempt, total = net + tax. `byCategory` (T28) splits net sales per tax category into taxed and exempt, from the order lines; reports closed before T28 have none.
- **Payments**: those orders' succeeded payments per method; card total includes tips (what the PSP charged), cash collected is the rounded cash without tips, plus the rounding given away.
- **Tips per staff**: the staff member on the payment, name from Catalog's roster. A tip refunded on the day is taken off whoever took the payment. Orders count = paid orders they took.
- **Refunds**: succeeded refunds completed inside the window, per method, with tax and tips refunded; pending cash refunds are counted.
- **Cancellations**: the day's cancelled orders, unpaid and paid.
- **Drawers**: sessions opened inside the window: float, cash sales, refunds, paid in/out, tip out, expected, counted, variance.
- **PSP**: our card payments of the day against the PSP's settled charges an hour either side of the window, matched by PSP reference; listed when not found, a different amount, or a charge of this store (or no store) we do not have. A difference logs an error (alerting is T31). When the PSP cannot be read the report says so and the close still goes ahead.
- **Net tax due** = tax collected − tax refunded on the day.

## API

| Method and path | Role | Notes |
|---|---|---|
| `GET /api/payments/day-closes/preview?businessDate=` | Manager | X report (default today), `blockers`, and the Z report in force (`closed`) |
| `POST /api/payments/day-closes` `{ businessDate? }` | Manager | 409 with `reasons` while a drawer of the day is open or a card payment is on a reader; 409 `day-closed` when already closed. 201 with the Z report |
| `POST /api/payments/day-closes/{id}/reopen` `{ reason }` | Owner | the version becomes `Superseded` (kept); the next close is version + 1 |
| `GET /api/payments/day-closes?from=&to=` | Manager | every version, newest first (default the last 31 days, at most 93) |
| `GET /api/payments/day-closes/{id}`, `GET …/{id}.pdf` | Manager | one close; its PDF |
| `GET /api/payments/exports/tips?from=&to=&format=csv` | Manager | `business_date,staff_id,staff_name,card_tips,cash_tips,orders_count`; UTF-8 with BOM and CRLF for Excel; from the Z report in force, live for open days; at most 93 days |

A closed day refuses a cash payment dated into it and a drawer reopen (409 `https://coffeeshop/problems/day-closed`) until an owner reopens it.

## Open points

- The tips CSV columns follow the spec; the payroll provider's import format (T02 B7) is not chosen yet.
- Card refunds are not matched against the PSP yet, only charges.
- Not checked against Stripe test mode: there are no Stripe keys in the environment.
