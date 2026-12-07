# T43 · Delivery platform integrations

**Phase:** 7 · **Estimate:** L (per platform: M)

## Goal
Orders from delivery apps (e.g. Uber Eats, DoorDash, Grubhub) arrive in Ordering and on the KDS automatically, menus/availability sync out, and commissions are tracked so the owner can check NYC fee caps.

## Plan refs
§4.2 delivery integrations (phase 3), §10.1 (delivery fees on taxable food are taxable; NYC caps on delivery app fees — verify current caps; track commissions per platform).

## Depends on
T18, T16, T19, T37 (channel model), T39 (reports).

## Scope
**In:** an `Integrations.Delivery` adapter (new container app, no own topic: it calls Ordering's API as a client and consumes `catalog.menu-events.v1` to push menus) **(design choice, keeps topic budget)**; per-platform adapters behind `IDeliveryPlatform`; webhook intake with signature verification; channel `Delivery:<platform>` (extend `OrderChannel`); payment recorded as `Method=Platform` (extend enum, optional field); delivery fee lines taxable; commission per order stored for reports; menu and availability push; order status push back (accepted, ready).
**Out:** own delivery fleet.

## Acceptance criteria
1. A test order from one platform's sandbox appears on KDS and in the Z report under its channel.
2. Menu change and "86" reflect on the platform within its API limits.
3. Report shows commissions per platform per month for fee-cap checks.
4. Contract extensions are additive (T07 compatibility test passes).

## Open points
- Platform API access often requires partner approval — start the application early.
- Verify current NYC delivery fee caps before starting.
