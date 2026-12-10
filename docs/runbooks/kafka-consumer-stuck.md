# Runbook: Kafka consumer stuck or outbox stuck

**When:** the alert *A module is more than 1 minute behind on Kafka* (`messaging.consumer.lag_seconds` > 60, severity 2) or *An outbox has an event unsent for more than 60 seconds* (`outbox.oldest_age_seconds` > 60, severity 2). Both fire only in opening hours.

How it works: each module writes its events to its own `outbox_messages` table in the same transaction as its data; a relay per module sends them to Event Hubs (Kafka). Each module consumes with its own consumer group (= module name). Lag is how long a group has been behind since it was last caught up, or how long its loop has not polled.

## Symptoms

- Consumer lag: the barista display does not get new orders (barista lag), orders stay "paid" without moving (ordering lag), receipts or loyalty points arrive late.
- Outbox stuck: the module's own API works, but nothing downstream sees its events.
- Workbook *Coffee shop operations*: tiles *Consumer lag per group* and *Outbox oldest unsent event* show which module.

## Checks

1. Which module? Workbook tile, or:
   ```kusto
   AppMetrics | where Name in ("messaging.consumer.lag_seconds", "outbox.oldest_age_seconds")
   | summarize max(Sum) by Name, Module = tostring(Properties.module), bin(TimeGenerated, 5m) | order by TimeGenerated desc
   ```
2. Logs of the host (Application Insights → Logs, `AppTraces`, last 30 min) for that module:
   - `Consumer group … Kafka error, backing off`: broker or auth trouble.
   - `out of the group (…) … creating the consumer again`: the consumer did not get back into its group after a broker problem and recreated itself (counter `messaging.consumer.restarts`). Once is fine; again and again means the group cannot stabilise (Event Hubs throttling or errors, step 3).
   - `topic missing … waiting`: an event hub was deleted or not created (`infra/topics.json`).
   - `message … failed (attempt …)` again and again: a handler fails on every message (then it goes to retry and DLQ; lag clears).
   - `Outbox relay … failed, retrying in …`: the relay cannot reach Event Hubs or the database.
   - `Outbox relay …: message … not sent (attempt …)`: Event Hubs refused that message (size, topic).
3. Event Hubs namespace → Metrics: `ThrottledRequests`, `ServerErrors`, `UserErrors`, `IncomingMessages` per entity. Throttling: 1 TU allows 1 MB/s or 1000 events/s in; a stuck relay that catches up can hit it briefly.
4. `/health` of the host: Kafka and database checks.
5. Azure status for Event Hubs in East US 2.

## Steps

1. **Restart the revision** (fixes a hung loop or a lost connection):
   ```bash
   RG=rg-coffeeshop-prod; APP=ca-coffeeshop-host
   REV=$(az containerapp revision list -n $APP -g $RG --query "[?properties.trafficWeight>\`0\`].name" -o tsv)
   az containerapp revision restart -n $APP -g $RG --revision $REV
   ```
   Consumers resume from their committed offsets; the relay resends unsent rows. Nothing is lost: offsets are committed only after a handler's transaction, and the inbox drops duplicates.
2. Auth errors (`SASL`, `401`, `Unauthorized`): the host identity `id-coffeeshop-host` needs *Azure Event Hubs Data Sender* and *Data Receiver* on the namespace (the Bicep assigns them; check nobody removed them).
3. A handler that hangs (lag grows, no errors): find the module's last `process` span in Application Insights (operation name `<topic> process`, dependency calls to Postgres). Usually a lock in Postgres: see [[docs/runbooks/postgres-pitr-restore#Slow or overloaded database|slow database]].
4. A bad deploy: [[docs/runbooks/rollback|rollback]].
5. Messages that keep failing end in the DLQ after the retry rounds (1, 5, 15 min): [[docs/runbooks/dlq-replay|DLQ replay]] once fixed.

### Outbox stuck

- Check the unsent rows (read-only, as the Entra admin through the bootstrap job's network, or with `az postgres flexible-server execute` from inside the VNet):
  ```sql
  SELECT count(*), min(created_at), max(attempts) FROM <module>.outbox_messages WHERE sent_at IS NULL;
  ```
- High `attempts` on one row: that message is rejected (too big, topic missing). Fix the cause and restart; never delete outbox rows by hand, other modules need those events.

## Rollback

Restart and rollback change no data. Offsets and the outbox are never edited by hand.

## Who to call

On-call developer, then the owner. Azure support for an Event Hubs incident. See [[docs/runbooks/README#Who to call|contacts]].
