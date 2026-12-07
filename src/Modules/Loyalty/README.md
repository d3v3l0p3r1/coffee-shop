# Loyalty module

Schema `loyalty` · routes `/api/loyalty` · consumer group `loyalty` · switch `Modules:Loyalty:Enabled`

Customer points. Phase 2 (T36): **off by default** (`Modules:Loyalty:Enabled=false`). Moved from Cosmos DB to the `loyalty` Postgres schema in T04.

| Endpoint | Purpose |
|---|---|
| `GET /api/loyalty/{customerId}` | account and balance |
| `POST /api/loyalty/{customerId}/redeem` | redeem points |

Consumes `OrderCompleted` (consumer group `loyalty`). Config: `Modules:Loyalty:PointsPerCurrencyUnit` (default 1).
