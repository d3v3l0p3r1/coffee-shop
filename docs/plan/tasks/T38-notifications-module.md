# T38 · Notifications module (email, SMS, push)

**Phase:** 6 · **Estimate:** M

## Goal
Customers are told when their order is ready, receive receipts by email, and managers get low-stock alerts, through Azure Communication Services, without other modules handling contact details.

## Plan refs
§6 Notifications row (consumes `OrderReady`, `ReceiptIssued`, `StockLevelLow`; small `notifications` schema), §9.1 (ACS), §3 (can stay disabled if the team is small), §10 (consent).

## Depends on
T36 (contacts, consent), T26, T29, T07.

## Scope
**In:** consumers; contact lookup through `ILoyaltyQueries` (in-process query interface from `CoffeeShop.Loyalty.Contracts`); templates; channels (email via ACS Email, SMS via ACS SMS, web push via VAPID for the customer PWA); send log; retries; opt-out; move receipt emailing from Payments to here.
**Out:** marketing campaigns.

## Design
```
notification_log (id pk, store_id, type, channel, recipient_ref -- customerId or 'manager-group', correlation_id,
  status -- Sent | Failed | Skipped, provider_message_id, error, created_at)   -- no addresses stored
push_subscriptions (customer_id, endpoint, p256dh, auth, created_at)          -- endpoint is not PII but delete on customer erase
```
| Event | Action |
|---|---|
| `OrderReady` with `Channel=Online` | look up contact (`ILoyaltyQueries.GetContactAsync` by order for guests, by customer otherwise) + consent → push if subscribed, else SMS (if phone + consent), else email |
| `ReceiptIssued` with `DeliveredVia=Email` request | (after migration) Payments publishes a request event or calls Notifications; email sent with PDF link (SAS 7 days) |
| `StockLevelLow` / `StockDepleted` | email + Teams webhook to store managers (from `ICatalogQueries.GetStaffRosterAsync`, role Manager, and their Entra emails) |

- Templates: Razor/Scriban templates in repo, per store branding, plain-text fallback.
- Rate limit per recipient; idempotency via inbox and `notification_log` unique (`type`, `correlation_id`, `channel`).
- SMS: US 10DLC or toll-free number registration needed for A2P SMS (lead time weeks) — start early.

## Acceptance criteria
1. Online order ready → customer notified once within 10 s on the preferred channel.
2. No email/phone stored in Notifications schema or logs.
3. Customers without consent for SMS/marketing are not messaged on that channel.
4. Low stock email reaches managers once per transition.

## Open points
- If the team is small, Notifications can stay disabled (`Modules:Notifications:Enabled=false`) and Payments keeps sending receipt emails.
- US SMS sender registration (10DLC/toll-free verification).
