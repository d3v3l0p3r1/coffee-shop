---
tags:
  - type/feature
  - module/loyalty
  - status/final
  - phase/2
aliases:
  - Loyalty customers
---

# Loyalty · Customers

Customer profiles and guest contacts: the only personal data in the system (task [[docs/plan/tasks/T36-customer-identity-and-loyalty|T36]]). Part of [[src/Modules/Loyalty/README|Loyalty]]; the API is listed there.

| File | Role |
|---|---|
| `CustomerModel.cs` | `Customer` (aggregate, `xmin`; `Erase(now)` nulls every personal field, the sign-in link and the card code), `CustomerStatus`, `NewCardCode()` (12 random characters without 0/O/1/I), `GuestContact` |
| `CustomerContracts.cs` | `ProfileRequest`, `ProfileDto`, `BalanceDto`, `HistoryEntryDto`, `LookupRequest`, `LookupDto` (first name and points only) |
| `CustomerEndpoints.cs` | `/me` (found by the token's `oid`, never by an id from the request), export, delete, the counter lookup; `NormalizePhone` to E.164 |

Never log a name, email or phone; the end-to-end scan checks the host log.
