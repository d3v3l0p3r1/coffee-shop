# Ordering module

Schema `ordering` · routes `/api/ordering` · consumer group `ordering` · switch `Modules:Ordering:Enabled`

Order lifecycle and pricing.

| Endpoint | Purpose |
|---|---|
| `GET /api/ordering/orders/{id}` | one order |
| `POST /api/ordering/orders` | place an order (prices from `ICatalogQueries`), publishes `OrderCreated` |
| `POST /api/ordering/orders/{id}/status` | Paid → Preparing → Ready → Completed, publishes `OrderCompleted` |

Consumes `PaymentSucceeded` → order Paid, publishes `OrderPlaced` (consumer group `ordering`). A declined card leaves the order pending.
Publishes to `ordering.order-events.v1`: `OrderCreated`, `OrderPlaced`, `OrderCancelled` (T18), `OrderCompleted`. Contracts: `CoffeeShop.Ordering.Contracts` (also the shared `OrderLine` and enums).
The scaffold's barista queue endpoint moved out: the Barista module (T19) owns the queue. Rebuilt in T18.
