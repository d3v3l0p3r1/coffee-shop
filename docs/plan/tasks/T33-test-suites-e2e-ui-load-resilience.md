# T33 · System test suites: end-to-end, UI, load and resilience

**Phase:** 4 (E2E and UI start in phase 2 and grow) · **Estimate:** M (light scope for a one-developer MVP)

## Goal
Automated proof that the full counter flow works across modules, that the UIs work on tablets, that the system handles 3× expected peak, and that orders are never lost or duplicated when parts fail.

## Plan refs
§13 (test levels, targets), §15 phase 4 exit ("load test passes"), R4, R3, A2.

## Depends on
T13 (first E2E), T18–T30.

## Scope
**In:** `tests/Integration` E2E suite with `Aspire.Hosting.Testing`; Playwright UI suite; k6 (or Azure Load Testing) scripts in `tests/Load`; resilience/chaos scenarios; CI wiring (nightly for heavy suites).
**Out:** unit and per-module integration tests (inside each task).

## Design

### E2E scenarios (Aspire testing, Fake PSP)
1. Counter card order: create → pay (Fake tap with tip) → KDS ticket → start → ready → `OrderCompleted` → stock deducted.
2. Counter cash order with rounding and cash tip → receipt document correct.
3. Declined card, then cash for the same order.
4. Cancel unpaid; cancel paid → automatic refund.
5. Partial refund → `RefundIssued` (and points reversal in phase 2).
6. Stock depletion → item hidden on menu → delivery → item back.
7. Day close with all the above → Z report golden values.

### UI (Playwright, against Aspire app, tablet viewport 1280×800)
POS: PIN, for-here/to-go, modifiers, card pay, cash pay, orders list, refund with manager override, offline flow (T30). KDS: ticket appears, start, ready, cancel, reconnect. Admin: create item, price change visible on POS.

### Load (k6, light: run from a laptop against the Prod environment before go-live, outside opening hours)
- Profile: **300 orders/hour** (A2 peak) for 15 min, plus one 5-minute burst at 600/hour with realistic mix (60% card, 40% cash, 1.8 items/order, 30% with modifiers), plus KDS clients connected and menu reads every 30 s per POS.
- Pass criteria: p95 `POST /orders` < 300 ms, p95 payment-to-KDS < 2 s, **Kafka consumer lag < 5 s**, 0 errors except injected declines, Postgres CPU < 70%.

### Resilience scenarios (manual script + automated where possible)
| Fault | Expectation |
|---|---|
| Kill the host mid-processing (several modules handling events at once) | no lost or duplicated effects in any module (compare counts) |
| One module's handler throws on every message | only that module's messages go to retry/DLQ; other modules keep processing (separate consumer groups) |
| Event Hubs/Kafka unavailable 2 min | APIs keep accepting orders (outbox grows), all delivered after recovery |
| Postgres restart | requests fail fast with 503, recover automatically |
| PSP errors / timeouts | `PaymentFailed`, cash still works |
| Duplicate delivery (replay a partition from offset 0) | state unchanged |

### CI
E2E on PR for changes in `src/**` (≤ 10 min budget; otherwise nightly); Playwright nightly + before release; load and resilience before go-live and before each major release.

## Acceptance criteria
1. All 7 E2E scenarios automated and green in CI.
2. Playwright suite green on the chosen tablet's browser engine (Chromium for Android tablets, WebKit for iPad).
3. Load test at 300 orders/hour (with the 600/hour burst) meets all pass criteria on Postgres B1ms; if not, move to B2s; report stored in `tests/Load/results/`.
4. Resilience: the host-kill, Kafka-outage and PSP-failure scenarios run once (the others are optional for MVP) with results documented; no lost or duplicated order, payment or ticket.
5. Domain logic coverage ≥ 80% (§13).
