---
tags:
  - type/tests
  - layer/e2e
  - phase/4
aliases:
  - E2E scenarios
---

# Scenarios

The T33 end-to-end scenarios on the whole local system (`AspireFixture`: Kafka, Postgres, migrate, host, fake PSP). Part of [[tests/Integration/README|Integration tests]]; task [[docs/plan/tasks/T33-test-suites-e2e-ui-load-resilience|T33]].

| File | What |
|---|---|
| `E2EShop.cs` | a shop of its own per test, set up and driven only through the HTTP APIs (owner, register with a manager's PIN, barista display); helpers to place, pay by card or cash, and wait for an order, ticket or refund state |
| `CounterScenarioTests.cs` | scenarios 1–6: card with tip to completed, cash with rounding and tip plus the receipt, declined then cash, cancel unpaid and paid (automatic refund), partial refund and `RefundIssued`, sold out ("86") and back |
| `DayCloseScenarioTests.cs` | scenario 7: a whole day closed, the Z report against hand-calculated golden values |
| `LoyaltyScenarioTests.cs` | scenario 8 (T36): sign-up, lookup by phone at the register, points for a completed card order, a reward reserved and confirmed on a cash order, and the personal data scan of every other schema, every topic and the host log |
| `ResilienceTests.cs` | Kafka paused while orders are taken; the host killed during payments. Runs alone (`ResilienceCollection`) after the parallel tests |
| `KafkaProbe.cs` | reads a topic from the start in a group of its own to check what a module published; `AllMessages` reads every topic for the scan |

Prices are picked for the fake PSP's magic cents: Flat white to go totals 5.18 (18 % tip on the reader), Cortado 4.13 (declined). A new store's tax rate cannot be set for today through the API (past rates are history), so `E2EShop` backdates it in `catalog.store_tax_rates` and lets the tax-rules update publish it.

Run: `dotnet test --project tests/Integration/CoffeeShop.AppHost.Tests` (Docker). CI runs them on every code change in `src/`.
