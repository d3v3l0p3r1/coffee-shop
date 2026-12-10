---
tags:
  - type/feature
  - module/catalog
  - status/final
  - phase/mvp
aliases:
  - Store settings
---

# Catalog · Stores

Store settings and sales tax configuration as data (task [[docs/plan/tasks/T17-store-settings-and-tax-config|T17]]). Part of [[src/Modules/Catalog/README|Catalog]]; endpoints are listed there.

## Data model (schema `catalog`)

| Table | Type | Notes |
|---|---|---|
| `stores` | `Store` | name, `code` (2–8 capitals or digits, prefix of receipt numbers, T26), address, `phone` (on receipts), `time_zone` (IANA), `currency char(3)`, `tax_jurisdiction`, `certificate_of_authority`, `receipt_footer`, `cash_max_bill`, `cash_rounding_increment` (0.01–1.00), `business_day_starts_at`, `opening_hours jsonb` (`[{ day, opens, closes }]`), `is_active`, `version` |
| `store_tax_rates` | `StoreTaxRate` | pk `(store_id, effective_from)`, `rate numeric(7,5)` (0 to under 1) |
| `store_tax_rules` | `StoreTaxRule` | pk `(store_id, tax_category, consumption_mode)`, `taxable` |

Not store-scoped: the id is the store, and owners and admins manage any store. All three are `[Audited]`; `Version` is `[AuditIgnore]`.

## Rules

- **Business date:** local date in the store's time zone minus `business_day_starts_at` (`Store.BusinessDate`). The current rate is the latest one with `effective_from ≤` that date (`Store.RateOn`).
- **Rates:** a rate effective on or before today's business date is history (orders were taxed with it). Adding, changing or deleting such a rate returns 409. Future rates can be added, changed and deleted. Ordering picks the rate effective at the order's time from the full list in the event (T18).
- **Rules:** a PUT must carry the complete `TaxCategory × ConsumptionMode` matrix, each cell exactly once. Anything else returns 400 and names the missing cells.
- **Settings:** IANA time zone, ISO currency, two-letter state, cash maximum bill in cents, opening hours one per weekday with closing after opening.

## Events

Every change raises `Version` and publishes `StoreSettingsChanged` (key = store id) with all rates and the full rule table (and, from T26, the store code, one-line address and phone for receipts; from T28, the tax jurisdiction for the sales tax report), plus the same state as snapshot `store:{id}` on `catalog.menu-snapshot.v1`. An update that changes nothing publishes nothing.

## Seed

`StoreSeed` (`IModuleDataSeed`, run by `CoffeeShop.Host migrate` after Catalog's migrations) creates the Manhattan shop when it is missing, and never changes it again. Its id is `019b0000-0000-7000-8000-000000000001`; use that store id in `infra/entra/assign-role.sh` and `add-device.sh`. Seed values:

- `America/New_York`, USD, `NY-NYC`.
- Tax rate 0.08875 from `Catalog:SeedStore:OpensOn` (default 2026-01-01).
- Cash rounding 0.05 and maximum bill 100.00.
- Business day starts at 04:00.
- The proposed rule table, where only `PackagedGroceryFood`/`ToGo` and `NotTaxable` are exempt.

The values wait for the accountant's sign-off (T02 B2), and the owner changes them through the API.

## Key files

| File | Role |
|---|---|
| `StoreModel.cs` | entities, business date, rate lookup |
| `StoreValidator.cs` | field rules; rule matrix completeness |
| `StoreEndpoints.cs` | API |
| `StoreSettings.cs` | apply a request, publish the event and the snapshot |
| `StoreSeed.cs` | the Manhattan seed and its options (`Catalog:SeedStore`) |
| `StoreContracts.cs` | request and response bodies |

Test: `StoreApiTests` in `CoffeeShop.Catalog.Tests`.
