# Scaffold gateway routes (kept for T44)

The first scaffold had a YARP gateway (`src/Gateway`) in front of five services. It was removed in T04: clients now reach `CoffeeShop.Host` through Container Apps ingress. When a module is extracted (T44), a YARP gateway comes back and must serve the **same public paths** as the host.

Scaffold routes (before T04, paths without the module prefix):

| Route | Path | Cluster (service) |
|---|---|---|
| catalog | `/api/menu/{**rest}` | Catalog, `http://localhost:5101` |
| ordering | `/api/orders/{**rest}` | Ordering, `http://localhost:5102` |
| payments | `/api/payments/{**rest}` | Payments, `http://localhost:5103` |
| inventory | `/api/inventory/{**rest}` | Inventory, `http://localhost:5104` |
| loyalty | `/api/loyalty/{**rest}` | Loyalty, `http://localhost:5105` |

Host paths since T04 follow `/api/<module>/...`:

| Module | Host path |
|---|---|
| Catalog | `/api/catalog/menu/...` |
| Ordering | `/api/ordering/orders/...` |
| Payments | `/api/payments/...` |
| Inventory | `/api/inventory/...` |
| Loyalty | `/api/loyalty/...` |

T44 gateway config for an extracted module: one route `"/api/<module>/{**rest}"` to the new service, everything else to the host.
