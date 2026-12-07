# T19 · Barista / KDS module

**Phase:** 2 · **Estimate:** M

## Goal
Paid orders appear on the barista display as tickets within 2 seconds; baristas move tickets through In progress and Ready; the rest of the system learns about it through events.

## Plan refs
§4.3 steps 5–6, §6 Barista row (station routing bar/food, SignalR hub), §7.2, §8.1 (short-lived tickets), §11 (order-to-ready SLA), §15 phase 2 exit ("Order placed on POS appears on KDS in < 2 s").

## Depends on
T06, T07, T09, T14, T15. Events from T18.

## Scope
**In:** ticket model, consumers, ticket actions, SignalR hub, station routing, purge, SLA metric.
**Out:** KDS UI (T21).

## Design

### Data model (`barista` schema)
```
tickets (id uuid pk, store_id, order_id uuid unique, order_number int, ticket_label varchar(20) null,
  channel, consumption_mode, status text,  -- New | InProgress | Ready | Done | Cancelled
  lines jsonb,           -- from OrderPlaced: name, size, qty, modifiers, notes, station
  stations text[],       -- distinct stations in the ticket
  received_at, started_at, ready_at, done_at, cancelled_at,
  started_by_staff_id, ready_by_staff_id, last_action_at)
```

### Consumers
| Event | Handling |
|---|---|
| `OrderPlaced` | insert ticket `New` (idempotent on `order_id`); push `TicketCreated` to hub. If a `Cancelled` marker already exists for the order (cancel arrived first), ignore. |
| `OrderCancelled` | if ticket exists and not `Done`: set `Cancelled`, push `TicketCancelled` (KDS shows it struck through for 30 s, then removes). If no ticket: insert a `Cancelled` marker row. |

### API (`/api/barista/...`)
| Method | Path | Role | Effect |
|---|---|---|---|
| GET | `/tickets?status=active&station=` | Barista, KdsDevice | `New`, `InProgress`, and `Ready` from the last 2 min, oldest first |
| POST | `/tickets/{id}/start` | Barista, KdsDevice | `New → InProgress`, publish `OrderInProgress` |
| POST | `/tickets/{id}/ready` | Barista, KdsDevice | `New/InProgress → Ready`, publish `OrderReady` |
| POST | `/tickets/{id}/undo` | Barista, KdsDevice | revert last action if < 10 s ago and its event has not been relayed yet; otherwise 409 (then the barista uses `recall`) |
| POST | `/tickets/{id}/recall` | Barista, KdsDevice | show a `Ready` / `Done` ticket again (no event) |

Actions are idempotent (repeating `ready` on a Ready ticket returns 200, no new event). Background job sets `Ready → Done` after 2 min (UI clears it).

### SignalR hub `/hubs/kds`
Group `store:{storeId}`; messages `TicketCreated`, `TicketUpdated`, `TicketCancelled`, `TicketRemoved` with the ticket DTO. On reconnect the client re-fetches `GET /tickets`. The host runs **one replica** in MVP (`maxReplicas=1`) because there is no backplane yet (Azure SignalR Service or Redis backplane in T40).

### Metrics
Histogram `barista.order_to_ready_seconds` (received → ready) and `barista.wait_to_start_seconds`, tagged by station; used by the T31 dashboard.

### Purge
Daily job deletes tickets older than 7 days.

## Acceptance criteria
1. From `OrderPlaced` produced to `TicketCreated` received by a SignalR client: p95 < 1 s locally, < 2 s in Azure end to end from POS.
2. Start/Ready publish exactly one event each, even when the button is pressed twice.
3. A cancel arriving before or after the ticket is handled correctly (both orders tested).
4. Station filter returns only tickets with at least one line for that station; lines are tagged with their station.
5. Ticket data older than 7 days is gone.

## Tests
Integration: consumers (incl. idempotency and cancel-before-place), API, hub messages with a SignalR test client, purge job.
