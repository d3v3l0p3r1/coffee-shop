# Runbook: replay dead-lettered messages

**When:** the alert *alert-coffeeshop-dlq* fires (any message into the event hub `platform.dlq.v1`, severity 2, T31), or a module logged `sent to the dead-letter topic`.

**Symptoms:** one order, payment or ticket did not move on in one module (for example an order paid but never on the barista display), while everything else works. Workbook tile *Dead-lettered messages per group* shows the module.

## 1. Find out why

Every message on `platform.dlq.v1` keeps its original payload and CloudEvents headers, plus:

| Header | Meaning |
|---|---|
| `x-target-group` | Module (consumer group) whose handler failed |
| `x-origin-topic`, `x-origin-partition`, `x-origin-offset` | Where the message first came from |
| `x-attempt` | Delivery attempt that gave up |
| `x-error-type`, `x-error-message` | Last exception (message cut at 1 KB) |

List them without changing anything:

```bash
export Kafka__BootstrapServers=<namespace>.servicebus.windows.net:9093 Kafka__Auth=EntraId   # Azure
dotnet run --project tools/DlqReplay -- list --from 2026-12-07T00:00:00Z
dotnet run --project tools/DlqReplay -- list --group ordering
```

Locally (Aspire) pass `--bootstrap localhost:<kafka port>` instead, or browse the topic in Kafka UI.
In Azure, run the tool as a person or identity with *Azure Event Hubs Data Owner* (read DLQ, write retry/origin) on the namespace; `az login` is enough for `DefaultAzureCredential`.

The trace of the failed attempt is in Application Insights: search for the message id (`messaging.message.id`).

## 2. Fix the cause

- `NonRetryableException` / invalid payload: a producer bug or a contract break. Fix and deploy the producer or the handler first; replaying before that only dead-letters the message again.
- Anything else (bug, missing data, an outage that outlasted the retry rounds): fix or wait for the dependency.

## 3. Replay

```bash
# Dry run first: shows what would be published
dotnet run --project tools/DlqReplay -- replay --group ordering --from 2026-12-07T08:00:00Z --dry-run
# Then for real, by id or by range
dotnet run --project tools/DlqReplay -- replay --id 01a2512d-9796-7729-adbe-8a6bcc9351ba
dotnet run --project tools/DlqReplay -- replay --group ordering --from 2026-12-07T08:00:00Z --to 2026-12-07T09:00:00Z
```

- **Default target:** `platform.retry.v1` addressed to the failed group (`x-target-group`), due at once. Only that module handles the message again, with the full retry cycle; other modules that already handled it are not disturbed.
- `--to-origin` republishes to the origin topic instead, so **every** consumer group sees it again. Use it only when several modules need it; they rely on the inbox (T09) to drop duplicates.
- Replay without any filter needs `--all`.
- The DLQ is never deleted from; it keeps messages for the topic retention (Event Hubs Standard: 7 days). Replaying the same message twice is safe once consumers are idempotent (T09), but avoid it.

## 4. Check

`messaging.consumed` for the module goes up and no new DLQ entries appear for the replayed ids (`list --id <id>` shows only the old entry).

## Rollback

A replay only publishes copies; the DLQ keeps the originals. A replay that fails again lands in the DLQ again, nothing else changes. Consumers drop duplicates through the inbox.

## Who to call

On-call developer (the fix usually needs code). See [[docs/runbooks/README#Who to call|contacts]].
