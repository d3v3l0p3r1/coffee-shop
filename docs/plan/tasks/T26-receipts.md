# T26 · Receipts (print and email) with NY sales tax

**Phase:** 3 · **Estimate:** M

## Goal
Every paid order can produce a receipt that shows NY sales tax correctly, can be printed at the counter or emailed, and is retained for 7 years.

## Plan refs
§4.2 (receipts print/email, NY sales tax shown, records 3+ years → 7 years), §10.1 (tax shown, tips separate, no fee line, certificate number if advised), §6 (`ReceiptIssued`), §10 personal data (no email in events).

## Depends on
T23, T24, T17 (store settings), T02 B5 (printer model).

## Scope
**In:** receipt numbering, receipt document model, PDF rendering, blob storage, print integration from POS, email delivery, reprint, `ReceiptIssued`.
**Out:** Notifications module email templates (moved there in T38).

## Design

### Receipt content
Store name, address, phone; (certificate of authority number if the accountant advises); date/time in store time zone; receipt number; order number; cashier first name; FOR HERE / TO GO; lines (qty, name, size, modifiers with price, line total, marker **T** for taxable lines); subtotal; discounts; "Taxable sales", "NY sales tax 8.875%"; total; for cash: "Cash rounding −$0.03", amount paid, tendered, change; for card: brand •••• last4, PSP reference; tip (shown separately, "Tip – thank you"); refunds (on refund receipts); footer text. **Never** a surcharge / processing fee line.

### Data model
```
receipts (id pk, store_id, order_id, receipt_number text unique, kind text -- Sale | Refund,
  refund_id null, document jsonb, pdf_blob_path, created_at, delivered_via text)
receipt_counters (store_id, year, last_number)
```
Receipt number: `<storeCode>-<yyyy>-<6-digit sequence>`, e.g. `MAN1-2026-000123`.

### Flow
1. On `PaymentSucceeded` (own event, handled in-process after commit) or `RefundIssued`, Payments builds the receipt `document` (JSON, all values final), renders a PDF (**QuestPDF**, check its community licence threshold, or a simple HTML-to-PDF) to `receipts/{storeId}/{yyyy}/{receiptNumber}.pdf`, publishes `ReceiptIssued{DeliveredVia=None}`.
2. POS calls `POST /api/payments/receipts/{orderId}/deliver { via: "Print" | "Email", email? }`.
   - **Print:** API returns the receipt `document`; the POS prints it on the LAN receipt printer through the printer vendor's browser SDK (Epson ePOS SDK for JavaScript or Star WebPRNT — choose with the printer, T02 B5). Printing does not depend on the cloud once the document is on the tablet.
   - **Email:** Payments sends the PDF through **Azure Communication Services Email** (sender domain verified); the address is used for sending only and **not stored** (only `delivered_via=Email`); events never include it.
3. `GET /api/payments/receipts/{orderId}` returns document + time-limited PDF URL (user delegation SAS, 5 min) for reprint.

## Acceptance criteria
1. Sale receipts for the two T18 worked examples show the correct taxable marker, tax line and totals; cash example shows rounding; card example shows tip separately.
2. Receipt numbers are unique and gap-free per store and year (concurrency test with parallel payments).
3. Print works on the chosen printer from the POS tablet; email arrives with the PDF attached.
4. No email address stored in DB, logs or events (test).
5. PDFs are stored in blob with 7-year retention (lifecycle policy: move to Cool after 30 days, Archive after 1 year, delete after 7 years).

## Tests
Unit: receipt document builder (snapshot tests of the JSON for several order types). Integration: numbering concurrency, blob write (Azurite), ACS email via a fake sender.

## Open points
- Accountant: whether the certificate number must be printed; exact wording of tax line.
