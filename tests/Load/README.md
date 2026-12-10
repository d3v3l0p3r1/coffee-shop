---
tags:
  - type/tests
  - layer/load
  - phase/4
aliases:
  - Load tests
  - Resilience runbook
---

# tests/Load

Load test and resilience checks of T33 ([[docs/plan/tasks/T33-test-suites-e2e-ui-load-resilience|task]]). They run **by hand**: before go-live and before each major release, against the real environment, outside opening hours. Part of [[tests/README|tests]]. Results go to `results/` (one file per run, named `YYYY-MM-DD-<environment>.md`).

## Load: `counter-peak.js` (k6)

Profile (plan A2 × 3): 300 orders/hour for 15 minutes, then a 5-minute burst at 600/hour. 60 % card, 40 % cash, 1.8 items per order (1, 2 or 3 lines), 30 % of lines with a modifier (required modifier groups always get one). Two POS clients read the menu every 30 s and two barista displays stay connected to the `/hubs/kds` hub. Each order: `POST /orders`, then the card payment on the fake reader (polled to `Succeeded`) or cash into the register's drawer, then the ticket polled on the barista display.

The environment's PSP is the fake one until go-live (R7), so the script pays the fake reader's magic totals (.13 declined, .14 no answer, .18 tip) in cash instead (`card_magic_total_paid_in_cash`). Never run it against a live Stripe account.

### Pass criteria

| Criterion | Where | Threshold |
|---|---|---|
| p95 `POST /orders` | k6 `http_req_duration{name:POST /orders}` | < 300 ms |
| p95 payment to KDS | k6 `payment_to_kds` (payment settled → ticket on the display) | < 2 s |
| Errors | k6 `http_req_failed` (the 409 "order not ready yet" retries are expected) and `checks` | 0 |
| Kafka consumer lag | Log Analytics, query below | < 5 s |
| Postgres CPU | Azure Monitor metric `cpu_percent` of `psql-coffeeshop-*` (also on the T31 workbook) | < 70 % |

k6 fails the run when one of its thresholds is crossed. If Postgres CPU goes over 70 % on B1ms, move to B2s (`infra/modules/postgres.bicep`, `sku`) and run again.

```kusto
// Consumer lag in seconds during the run (T31 metric messaging.consumer.lag_seconds, per module)
AppMetrics
| where TimeGenerated between (datetime(<start>) .. datetime(<end>))
| where Name == "messaging.consumer.lag_seconds"
| extend Module = tostring(Properties["module"])
| summarize MaxLagSeconds = max(Max) by Module, bin(TimeGenerated, 1m)
| summarize MaxLagSeconds = max(MaxLagSeconds) by Module
```

### Running it

1. Install k6 (<https://grafana.com/docs/k6/latest/set-up/install-k6/>).
2. Prepare the store: a staff member with a PIN on the store (a cashier is enough), an active card reader registered (`Settings > Readers`), the menu in place.
3. Tokens: the register's device token (`DEVICE_TOKEN`, an Entra access token of a POS device account of the store) and a barista display's (`KDS_TOKEN`). Locally `DEV_TOKENS=1` gets both from `POST /dev/token`.
4. Run, writing the summary next to the report:

```bash
# Azure (outside opening hours; the app scales to zero, the first requests wake it)
k6 run -e BASE_URL=https://<api host> -e STORE_ID=<store id> -e STAFF_ID=<staff id> -e STAFF_PIN=<pin> \
       -e DEVICE_TOKEN=<token> -e KDS_TOKEN=<token> \
       --summary-export tests/Load/results/$(date +%F)-prod.json tests/Load/counter-peak.js

# Local smoke run against `aspire run` with the DevSeed demo data (Alex, 1234): 4× speed, 2 minutes
k6 run -e BASE_URL=http://localhost:<host port> -e DEV_TOKENS=1 -e STAFF_ID=019b0000-0000-7000-8000-00000000d001 -e STAFF_PIN=1234 \
       -e SCALE=4 -e PEAK_MINUTES=1 -e BURST_MINUTES=1 tests/Load/counter-peak.js
```

Options: `SCALE` (multiplies the order rate), `PEAK_MINUTES`, `BURST_MINUTES`, `POS_COUNT`, `KDS_COUNT`, `DEVICE_ID` (default: a new register, which opens its own drawer with a $100 float; close and count it after the run, and close the test day's orders out of the reports, see below).

After a run on Prod: the orders are real orders of the business day. Run it on a day the shop is closed, or cancel them before the day close, and note it in the report.

## Resilience

| Fault | Expectation | How it is checked |
|---|---|---|
| Host killed mid-processing (several modules handling events) | no lost or duplicated effects | **Automated**: `ResilienceTests` in [[tests/Integration/README\|CoffeeShop.AppHost.Tests]] kills the host process tree after 5 of 20 cash payments while Payments, Ordering and Barista handle the events; the register retries with the same payment ids; one payment, order snapshot, cash movement, order payment and ticket per order; outboxes drained |
| Kafka / Event Hubs unavailable | APIs keep accepting orders (outbox grows), all delivered after recovery | **Automated**: `ResilienceTests` pauses the broker 45 s (past the 30 s consumer session timeout) while 5 orders are taken, then checks every order reaches Payments, gets paid and gets one ticket. In Azure: the Event Hubs namespace cannot be stopped; block it for 2 minutes instead (networking: disable public access, then enable) and repeat the same steps by hand |
| PSP errors / declines | `PaymentFailed`, cash still works | **Automated**: scenario 3 (declined card, then cash). Timeout by hand: an order totalling .14 on the fake reader fails with `Timeout` after 90 s; then cash |
| One module's handler throws on every message | only that module's messages go to retry/DLQ; others keep processing | Covered by the Messaging tests (retry topic, DLQ, separate consumer groups, `ConsumerTests`). By hand: [[docs/runbooks/kafka-consumer-stuck\|kafka-consumer-stuck]] |
| Postgres restart | requests fail fast with 503, recover automatically | By hand, optional for MVP: restart the server (Azure portal or `az postgres flexible-server restart`), call `GET /health` and `POST /api/ordering/orders/quote` during the restart, expect fast 503s and recovery without a host restart |
| Duplicate delivery (replay a partition from offset 0) | state unchanged | Redelivery is automated (`WalkingSkeletonTests`). Full replay by hand, locally: stop the host, `kafka-consumer-groups --bootstrap-server <kafka> --group payments --reset-offsets --to-earliest --all-topics --execute`, start the host, compare counts in `payments.payments`, `payments.order_snapshots` before and after |

Record each manual run in `results/` with the date, the environment, what was done and the counts compared.
