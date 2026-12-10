---
tags:
  - type/project
  - layer/web
  - status/mvp
  - phase/mvp
aliases:
  - Admin
  - Back office
  - Admin portal
---

# CoffeeShop.Admin

The back office: a Blazor WebAssembly app (MudBlazor) for managers and owners on a laptop (task [[docs/plan/tasks/T22-back-office-admin-mvp|T22]]). Served by [[src/Web/CoffeeShop.Admin.Host/README|Admin.Host]]; calls the API host directly with the signed-in user's token. Not a PWA: no service worker, nothing offline. Part of [[src/Web/README|Web]].

## Pages

| Route | Page | Who | What |
|---|---|---|---|
| `/menu` | `Items.razor` | Manager, Owner | search, category filter, show deleted, sold-out switch per item |
| `/menu/items/new`, `/menu/items/{id}` | `ItemEditor.razor` | Manager, Owner | name, category, description, tax category, station, calories, sizes, modifier groups, allergens (common ones as checkboxes plus free text), picture (picked first, uploaded after the save), availability, delete; leaving with unsaved changes asks first (`NavigationLock`) |
| `/categories` | `Categories.razor` | Manager, Owner | add, rename, deactivate; reorder by drag or the arrows |
| `/modifier-groups` | `ModifierGroups.razor` + `ModifierGroupDialog` | Manager, Owner | groups with min/max and options (price deltas, default, sold out) |
| `/store` | `StoreSettings.razor` | Owner edits, Manager reads | name, store code (receipt numbers) and phone, address, hours, tax jurisdiction, cash rounding, largest bill; future tax rates (started rates cannot change); the tax-rule matrix (for here / to go per tax category) |
| `/staff` | `Staff.razor` + `StaffDialog`, `PinDialog` | Manager, Owner | add and edit staff, deactivate, set a PIN; only an owner can give the Owner role |
| `/day-close` | `DayClose.razor` | Manager, Owner | the X report of a day (default today) with what blocks the close, Close the day, the Z report in force with its PDF, reopen with a reason (owner), the last 31 days, tips CSV for payroll (T27) |
| `/sales-tax` | `SalesTax.razor` | Manager, Owner | the NY quarter (or any dates) from the closed Z reports: figures, exempt by tax category, warnings (days not closed, monthly-filing threshold), closed days, CSV and PDF; the owner records the accountant's review (T28) |
| `/audit` | `Audit.razor` | Owner | Catalog's audit log: filter by entity, record id, user, dates; 50 per page, "Older changes" |

Server validation errors come back keyed by field (`sizes[1].price`) and show under that field (`Forms/FormErrors.cs`); the forms also check the same rules first (`ItemForm.Validate` mirrors Catalog's `MenuValidator`).

## Key files

| Path | Role |
|---|---|
| `Api/AdminApi.cs`, `Api/AdminModels.cs` | typed client of `/api/catalog/admin/**`, `/api/catalog/stores/**`, `/api/catalog/staff/**`, `/api/catalog/admin/audit`, and Payments' `/api/payments/day-closes/**` and `/api/payments/exports/tips` (T27), `/api/payments/reports/sales-tax/**` (T28); errors as `ApiException` (Web.Shared) |
| `Auth/AdminSession.cs` | `IAdminSession`: `EntraAdminSession` (MSAL, app roles Manager / Owner) or `DevelopmentAdminSession` (role buttons, `POST /dev/token`); `CanManageMenu`, `CanEditStore`, `CanAssignOwner` |
| `Auth/AdminAuthHandler.cs` | bearer token on every API call |
| `wwwroot/js/download.js` | `coffeeShopDownload`: saves bytes fetched with the token (Z report PDF, tips CSV) as a file |
| `Forms/` | `ItemForm`, `ModifierGroupForm`, `StoreForm`, `FormErrors`, `SalesTaxPeriods` (NY quarters) (plain classes, unit tested) |
| `Layout/MainLayout.razor`, `AdminTheme.cs` | app bar, navigation by role, sign-in and no-access gates |

## Not in the MVP

Recipes (needs Inventory, T29), combos (API only), the accountant's sign-off date for the tax matrix, Payments and Inventory audit entries. Entra sign-in is wired but only Development mode is tested.

## Run and test

`aspire run` starts it as resource `admin` (http://localhost:5127, Development sign-in). Tests: [[tests/Web/README|tests/Web]] (`CoffeeShop.Admin.Tests`, bUnit) and [[tests/E2E/README|tests/E2E]] (`AdminTests`, Playwright: a new item and a price change reach an open POS within 2 s).
