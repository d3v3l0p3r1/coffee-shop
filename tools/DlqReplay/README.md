---
tags:
  - type/project
  - type/tool
aliases:
  - DlqReplay
---

# tools/DlqReplay

Console tool that lists and replays messages from `platform.dlq.v1` (T08). A thin wrapper over `DeadLetterReplayer` in [[src/BuildingBlocks/CoffeeShop.Messaging/README|Messaging]]. Procedure: [[docs/runbooks/dlq-replay|DLQ replay runbook]].

```bash
dotnet run --project tools/DlqReplay -- list --bootstrap localhost:9092
dotnet run --project tools/DlqReplay -- replay --group payments --from 2026-12-01T00:00:00Z --dry-run
```

| Option | Meaning |
|---|---|
| `--bootstrap` | brokers (else `Kafka__BootstrapServers`; auth from the usual `Kafka__*` settings) |
| `--id`, `--from`, `--to`, `--group` | filters: `ce_id` (repeatable), dead-letter time window, failed consumer group |
| `--to-origin` | republish to the origin topic for all groups, instead of the retry topic for the failed group only |
| `--all` | replay with no filter |
| `--dry-run` | show what would be replayed |
