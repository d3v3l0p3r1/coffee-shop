# T17 · Store settings and sales tax configuration

**Phase:** 2 · **Estimate:** M

## Goal
Each store has its settings (time zone, tax rates with effective dates, tax rules by category and consumption mode, cash rules, certificate number) as data, never as code, and every module that needs them gets them through `StoreSettingsChanged`.

## Plan refs
§10.1 sales tax (rate per store with effective date, TaxCategory, dine-in/to-go, combos, rounding), cash rules (max bill, rounding), Certificate of Authority, §8.4 (time zone per store), D14 (build), ADR-013, ADR-015.

## Depends on
T16 (same module), T02 B2 (accountant sign-off on the rule table — **blocking** for the seed data, not for the code).

## Scope
**In:** `stores`, `store_tax_rates`, `store_tax_rules` tables; admin API; seed for the Manhattan shop; `StoreSettingsChanged` event and snapshot.
**Out:** the tax calculation itself (T18); reports (T27, T28).

## Design

### Data model (`catalog` schema)
```
stores (id, name, address_line1, city, state, postal_code, time_zone, currency char(3),
        tax_jurisdiction text, certificate_of_authority text null, receipt_footer text null,
        cash_max_bill numeric(12,2), cash_rounding_increment numeric(12,2),
        business_day_starts_at time,            -- e.g. 04:00 local; orders before belong to previous day
        opening_hours jsonb,                     -- per weekday, used for alerts and minReplicas schedule
        is_active, version int, created_at, updated_at)
store_tax_rates (store_id, rate numeric(7,5), effective_from date, pk(store_id, effective_from))
store_tax_rules (store_id, tax_category text, consumption_mode text, taxable boolean,
                 pk(store_id, tax_category, consumption_mode))
```

### Seed for the first shop (to be confirmed by the accountant, T02 B2)
| Field | Value |
|---|---|
| time_zone | `America/New_York` |
| currency | `USD` |
| tax_jurisdiction | `NY-NYC` |
| tax rate | `0.08875` effective from opening date (4% state + 4.5% city + 0.375% MCTD) |
| cash_rounding_increment | `0.05` (round **down** only, T24) |
| cash_max_bill | owner decision; default `100.00` (law allows refusing bills over $20) |
| business_day_starts_at | `04:00` |

Tax rules (proposed, accountant to confirm):
| TaxCategory | DineIn | ToGo |
|---|---|---|
| `PreparedFoodAndDrink` (all hot/iced drinks, sandwiches, heated or prepared food) | taxable | taxable |
| `PackagedGroceryFood` (unheated food sold as a grocery store would, e.g. whole bagels by the dozen, packaged snacks) | taxable | **exempt** |
| `NonFood` (mugs, merchandise, whole-bean coffee bags? → accountant) | taxable | taxable |
| `NotTaxable` (gift card sales) | exempt | exempt |

### API (`/api/catalog/stores/...`)
| Method | Path | Role |
|---|---|---|
| GET | `/stores/current` | any authenticated (device or staff): settings for the caller's store, including the **current** tax rate and full rule table |
| GET | `/stores` | Owner, Admin |
| PUT | `/stores/{id}` | Owner, Admin |
| POST | `/stores/{id}/tax-rates` | Owner, Admin — add a future rate `{ rate, effectiveFrom }` (past rates are immutable) |
| PUT | `/stores/{id}/tax-rules` | Owner, Admin — replace the rule table |

### Events
`StoreSettingsChanged` (T07) on every change, full state incl. all rates (consumers pick the rate effective at the order's time), key `storeId`; snapshot `store:{storeId}`.

## Acceptance criteria
1. The seed creates the Manhattan store with the values above; `GET /stores/current` returns them.
2. Adding a rate effective next month does not change today's quotes; on that date Ordering uses the new rate without deploy (tested with a fake clock in T18).
3. Past tax rates cannot be edited or deleted (409).
4. Every change emits `StoreSettingsChanged`; Ordering and Payments replicas update within 2 s.
5. The rule table is a complete matrix (every category × mode); a PUT with a missing cell is rejected.

## Tests
Integration: API, validation, event emission; idempotent replay of `StoreSettingsChanged` in consumers is tested in T18/T23.
