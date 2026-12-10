# Runbook: roll back a deployment

**When:** the new revision misbehaves after the traffic switch: the alerts *Host 5xx above 2%* or *availability* (severity 1, `/health` fails from both test locations), failed orders, errors in the workbook's *Error rate per module* right after a deploy.

**Checks:** did a deploy happen in the last hours (GitHub Actions → *Deploy*, `az containerapp revision list`)? If not, the cause is elsewhere: database ([[docs/runbooks/postgres-pitr-restore#Slow or overloaded database|slow database]]), Kafka ([[docs/runbooks/kafka-consumer-stuck|consumer stuck]]) or Azure (status page). `/health` lists which check fails.

The previous revision stays active for 24 h after each deploy (label `previous`), so rollback is a traffic switch, not a redeploy. It takes seconds.

```bash
RG=rg-coffeeshop-prod; APP=ca-coffeeshop-host
az containerapp revision list -n $APP -g $RG -o table \
  --query "[].{name:name, active:properties.active, traffic:properties.trafficWeight, created:properties.createdTime}"
az containerapp ingress traffic set -n $APP -g $RG --revision-weight <previous revision>=100
```

- If the previous revision was already deactivated (> 24 h), activate it first: `az containerapp revision activate -n $APP -g $RG --revision <name>`.
- Database: migrations are backward compatible (expand → migrate → contract, [db-migrations.md](db-migrations.md)), so the previous revision runs on the migrated schema. Never roll back a migration by hand.
- Kafka: events written by the bad revision stay on the topics; consumers of the previous revision must handle them (contracts only add optional fields). If a bad event poisons a consumer, it ends in the DLQ: [dlq-replay.md](dlq-replay.md).
- Then fix forward: revert the commit on `main`; the Deploy workflow ships the revert as a new revision.
- Record what happened in the [[docs/runbooks/README#Incident log|incident log]].

## Who to call

On-call developer; tell the owner when customers were affected. See [[docs/runbooks/README#Who to call|contacts]].
