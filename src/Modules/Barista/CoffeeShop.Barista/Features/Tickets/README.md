---
tags:
  - type/feature
  - module/barista
  - status/final
  - phase/mvp
aliases:
  - Barista tickets
---

# Barista · Tickets

The KDS ticket (task [[docs/plan/tasks/T19-barista-kds-module|T19]]). Part of [[src/Modules/Barista/README|Barista]]; the API is listed there.

## Data model (schema `barista`)

| Table | Type | Notes |
|---|---|---|
| `tickets` | `Ticket` | store-scoped aggregate (`xmin`); `order_id` unique; `order_number`, `ticket_label` (cup name), `customer_id`, `channel`, `consumption_mode`; `status` `New`, `InProgress`, `Ready`, `Done`, `Cancelled`; `lines jsonb` (`TicketLine[]`: name, size, quantity, modifier texts, notes, station, combo id; no prices); `stations text[]` (distinct stations of the lines to make, combo headings excluded); `received_at`, `started_at`, `ready_at`, `done_at`, `cancelled_at`, `started_by_staff_id`, `ready_by_staff_id`, `last_action_at`, `last_action`; `placed` false for a cancel marker |

Indexes: `(store_id, status, received_at)` for the list, `received_at` for the purge.

## Files

| File | Role |
|---|---|
| `TicketModel.cs` | `Ticket` with `Place`, `Marker`, `Start`, `MarkReady`, `Undo`, `Recall`, `MarkDone`, `Cancel` (each returns false when nothing changes); `TicketLine`, `TicketDto` |
| `TicketHandlers.cs` | `OrderPlaced` → New ticket (ignored when a ticket or marker exists); `OrderCancelled` → Cancelled unless Done, or a marker row when the ticket is not there yet |
| `TicketEndpoints.cs` | the API; `TicketDesk` runs start/ready/recall (load, change, publish to the outbox, save; retried on an `xmin` conflict, so a double tap gives one event) |
| `KdsHub.cs` | hub, `TicketNotifications` (collected per scope, sent after commit) and its interceptor |
| `TicketHousekeeping.cs` | background job: Ready → Done after `ReadyToDone` (`TicketRemoved`), deletes tickets older than `Retention` |
| `BaristaMetrics.cs` | the SLA histograms, recorded once per station of the ticket, and a log line per Ready with `OrderToReadySeconds` (p50/p95 in the T31 workbook) |

## Undo

Undo locks the ticket (`FOR UPDATE`), then deletes the last action's unsent outbox row (`message_key` = order id, `type` = the event's `ce_type`, `sent_at IS NULL`). The relay also locks the rows it sends, so either the delete wins and the ticket reverts, or the row is already sent and the answer is 409 (the barista uses `recall`). With the relay running, events usually leave within milliseconds, so undo mostly helps when Kafka is slow or down.
