---
tags:
  - type/feature
  - module/payments
  - status/final
  - phase/mvp
aliases:
  - Receipts
---

# Payments · Receipts

Sale and refund receipts with the NY sales tax line (task [[docs/plan/tasks/T26-receipts|T26]]): numbered per store and year without gaps, kept 7 years as JSON and PDF, printed on the POS or emailed through Azure Communication Services. Part of [[src/Modules/Payments/README|Payments]].

| File | Role |
|---|---|
| `Receipt.cs` | `receipts` (store-scoped): order, payment, refund (refund receipts), `ReceiptNumber`, `Kind` (`Sale`, `Refund`), `Document` (jsonb, every printed value), `PdfBlobPath`, `DeliveredVia` (`Print`, `Email`, `None`), `DeliveredAt`; `receipt_counters` (store, year, last number) |
| `ReceiptDocument.cs` | the document: store (name, address, phone, Certificate of Authority), local time, order number, cashier first name, mode (`FOR HERE`/`TO GO`), lines with modifiers and a taxable flag, subtotal, discounts, taxable sales, tax label and amount, total, payment (card brand and last 4 and PSP reference, or cash with rounding, tendered and change), tip, refund, footer |
| `ReceiptBuilder.cs` | pure: builds the document from the order snapshot, payment, refund and store; `TaxLabel` gives "NY sales tax 8.875%" |
| `ReceiptService.cs` | `IssueSaleAsync` / `IssueRefundAsync` inside the caller's transaction (idempotent per payment or refund): next number with `INSERT … ON CONFLICT DO UPDATE … RETURNING`, so parallel sales never share or skip a number; publishes `ReceiptIssued{None}` |
| `ReceiptPdf.cs` | QuestPDF (Community licence, free under USD 1M revenue), 80 mm continuous page |
| `ReceiptStorage.cs` | `IReceiptStore`: `BlobReceiptStore` (container `receipts`, read link = SAS for 5 minutes, user delegation SAS under managed identity) or `FileReceiptStore` (local runs and tests) |
| `ReceiptPdfWorker.cs` | renders missing PDFs every `Payments:ReceiptPdfInterval` (10 s), 20 at a time, at `{storeId}/{year}/{number}.pdf`; `ReceiptFiles` renders on demand when a PDF is asked for before the worker |
| `ReceiptEmail.cs` | `IReceiptEmailSender`: `AcsReceiptEmailSender` (`Email:Endpoint`, `Email:Sender`, managed identity) or `InMemoryReceiptEmailSender` (no ACS configured); the address is used for the one send and never stored or logged |
| `ReceiptEndpoints.cs` | API below |
| `StaffNames.cs` | cashier first name from Catalog's staff roster (`ICatalogQueries`, optional) |

## Number

`{store code}-{year}-{n:000000}`, e.g. `MAN1-2026-000042`. The store code comes from Catalog (`Store.Code`, 2–8 capitals or digits); without one, the last 6 hex digits of the store id. The year is the calendar year of the issue time in the store's time zone; numbering restarts at 1 each year.

## API (Cashier)

| Method and path | Notes |
|---|---|
| `GET /api/payments/receipts/{orderId}` | the order's receipts (sale and refunds) with the document and `pdfUrl` |
| `POST /api/payments/receipts/{orderId}/deliver` | `{ via: Print \| Email, email?, receiptId? }` → the receipt; records how it was given. 404 before the receipt exists, 400 for a bad address, 502 when the email could not be sent |
| `GET /api/payments/receipt-files/{id}` | the PDF (local runs; in Azure `pdfUrl` is a SAS link) |

## Open points

- Printer model not chosen (T02 B5): the POS prints the receipt with the browser's print dialog; the vendor SDK replaces it later.
- Tax line wording and whether the Certificate of Authority number is printed: to confirm with the accountant.
- ACS email and the 7-year lifecycle rule are verified only once Azure is deployed.
