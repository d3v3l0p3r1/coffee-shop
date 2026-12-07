# Ordering module

Schema `ordering` · routes `/api/ordering` · consumer group `ordering` · switch `Modules:Ordering:Enabled`

Order lifecycle and pricing.

| Endpoint | Purpose |
|---|---|
| `GET /api/ordering/orders/{id}` | one order |
| `POST /api/ordering/orders` | place an order (prices from `ICatalogQueries`), publishes `OrderPlaced` |
| `POST /api/ordering/orders/{id}/status` | Paid → Preparing → Ready → Completed, publishes `OrderCompleted` |

Consumes `PaymentCompleted`, `PaymentFailed` (consumer group `ordering`).
The scaffold's barista queue endpoint moved out: the Barista module (T19) owns the queue. Rebuilt in T18.
