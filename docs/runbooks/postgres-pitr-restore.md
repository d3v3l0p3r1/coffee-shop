# Runbook: restore Postgres to a point in time

**When:** data was destroyed or corrupted (a bad migration that was not backward compatible, a wrong manual statement, an app bug that wrote wrong data at scale), or the server is lost. Not for a single wrong order: fix that through the app (refund, cancel, reopen a day).

Azure Database for PostgreSQL Flexible Server keeps automated backups for **35 days** (point-in-time restore, PITR). A restore always creates a **new server**; the old one stays as it is. The restore drill itself (monthly test) is task T34.

## Symptoms

- Rows missing or wrong across many orders, payments or menu items after a specific moment.
- A migration job failed half-way outside its transaction, or someone ran SQL by hand.
- The server is gone or will not start.

## Checks

1. **When** did it go wrong? The last good moment, in UTC. Use the audit log (`<module>.audit_log`), Application Insights (first errors), the deploy time (GitHub Actions *Deploy*) or `az postgres flexible-server show` (state).
2. What would be lost: everything written after the restore point. Sales since then must be entered again (paper slips, see [[docs/runbooks/internet-down-at-shop|internet down]]) or recovered from the old server.
3. Is a full restore needed? Often a fix-forward migration or a repair script is safer. Decide with the owner.

## Steps

1. Stop writes: deactivate the live revision, so nothing writes to the old server while you restore (the shop goes to paper mode).
   ```bash
   RG=rg-coffeeshop-prod; APP=ca-coffeeshop-host; OLD=$(az postgres flexible-server list -g $RG --query "[0].name" -o tsv)
   REV=$(az containerapp revision list -n $APP -g $RG --query "[?properties.trafficWeight>\`0\`].name" -o tsv)
   az containerapp revision deactivate -n $APP -g $RG --revision $REV
   ```
2. Restore into the same VNet subnet and private DNS zone (takes 10 to 30 minutes for our size):
   ```bash
   NEW=$OLD-r$(date +%Y%m%d%H%M)
   az postgres flexible-server restore -g $RG --name $NEW --source-server $OLD \
     --restore-time "2026-12-10T14:05:00Z" \
     --subnet $(az network vnet subnet show -g $RG --vnet-name vnet-coffeeshop -n pg --query id -o tsv) \
     --private-dns-zone $(az network private-dns zone list -g $RG --query "[0].id" -o tsv)
   ```
   Entra authentication, the Entra admin and the host's database role come with the restore (they are in the database).
3. Check the data on the new server (counts of orders and payments around the restore time, the last Z report).
4. Point the host and the migrate job to the new server:
   ```bash
   FQDN=$(az postgres flexible-server show -g $RG -n $NEW --query fullyQualifiedDomainName -o tsv)
   CS="Host=$FQDN;Database=coffeeshop;Username=id-coffeeshop-host;Ssl Mode=Require"
   az containerapp update -n $APP -g $RG --set-env-vars "ConnectionStrings__coffeeshop=$CS"   # a new revision, with traffic
   az containerapp job update -n job-coffeeshop-migrate -g $RG --set-env-vars "ConnectionStrings__coffeeshop=$CS"
   ```
   The env change creates a new revision; check that it has 100% traffic (`az containerapp ingress traffic show -n $APP -g $RG`).
5. Smoke test: `/health` is 200, the POS loads the menu, a test cash sale and its refund.
6. Kafka: events published after the restore point are still on the topics (7 days). Consumers ignore duplicates (inbox), but other modules may now hold data newer than the restored module. Check with the developer whether a replay or a repair is needed.
7. **Before the next Bicep deployment:** `main.bicep` still names the old server, so a deploy would point the host back to it. Until the Bicep takes the server name as a parameter (follow-up with T34), either do not run the Bicep, or delete the old server once the new one is confirmed and restore again from the new one under the original name.
8. Keep the old server stopped (not deleted) for 7 days for investigation: `az postgres flexible-server stop -g $RG -n $OLD`.

## Rollback

The old server is untouched: point the host back to it (step 4 with the old FQDN), or activate the old revision again (`az containerapp revision activate`).

## Slow or overloaded database

The alert *Postgres CPU above 80%* (severity 3) or slow requests:

1. Workbook: Postgres CPU, connections, storage.
2. Long-running queries and locks (as the Entra admin): `SELECT pid, now() - query_start AS age, state, wait_event_type, query FROM pg_stat_activity WHERE state <> 'idle' ORDER BY age DESC;`
3. A runaway query: `SELECT pg_cancel_backend(<pid>);` (then `pg_terminate_backend` if it does not stop).
4. Sustained load on B1ms (1 vCore, burstable): CPU credits run out. Scale up for the day (`az postgres flexible-server update --sku-name Standard_B2s --tier Burstable`, a short restart) and tell the owner about the cost.
5. Storage above 80%: increase storage (cannot be decreased) or clean up old data according to the retention rules.

## Who to call

On-call developer and the owner (a restore loses data: the owner decides). Azure support for a server failure. See [[docs/runbooks/README#Who to call|contacts]].
