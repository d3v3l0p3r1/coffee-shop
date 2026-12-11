# Runbook: restore Postgres to a point in time

**When:** data was destroyed or corrupted (a bad migration that was not backward compatible, a wrong manual statement, an app bug that wrote wrong data at scale), or the server is lost. Not for a single wrong order: fix that through the app (refund, cancel, reopen a day).

Azure Database for PostgreSQL Flexible Server keeps automated backups for **35 days** (point-in-time restore, PITR; `backupRetentionDays: 35` in `infra/modules/postgres.bicep`). A restore always creates a **new server**; the old one stays as it is. Two ways back:

- **Whole database** (below, "Steps"): the host moves to the restored server. Everything written after the restore point is lost in every module.
- **One module only** ("One module only"): one module's schema is copied back from the restored server into the live one; the other modules keep their data. Use it when the damage is in one module (a bad migration or statement in `payments`, say).

The monthly drill is at the end ("Monthly restore drill").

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
7. **Before the next Bicep deployment:** `main.bicep` would recreate and use the original server name. Deploy with the restored server's name: `COFFEESHOP_PG_SERVER_NAME=$NEW az deployment group create -g $RG -f infra/main.bicep -p infra/main.bicepparam` (parameter `postgresServerName`). Write the name into the deployment notes; it stays the server from now on.
8. Keep the old server stopped (not deleted) for 7 days for investigation: `az postgres flexible-server stop -g $RG -n $OLD`.

## One module only

The module's tables in the live database are emptied and filled from the restored server in one transaction (`CoffeeShop.Host restore-module`, `ModuleRestore` in [[src/BuildingBlocks/CoffeeShop.Persistence/README|Persistence]]). The rows they held are kept in `<module>_pre_restore_<yyyyMMddHHmm>` (plain tables). Sequences take the restored values. The command refuses a restored server whose migrations for that module differ from the live one.

1. Stop the host (step 1 above). Nothing may write the module meanwhile, and the consumer group must be empty for the rewind.
2. Restore the server to the time T (step 2 above) and wait until it is ready. Note T.
3. Dry run, compares row counts per table (job logs):
   ```bash
   infra/scripts/restore-module.sh payments $NEW
   ```
4. Apply, and rewind the module's Kafka consumer group to T, so it handles again the events it got after T (its restored inbox has forgotten them; the inbox drops what it still knows):
   ```bash
   infra/scripts/restore-module.sh payments $NEW 2026-12-10T14:05:00Z --apply
   ```
   Exit code 0 and the log `Schema payments: restored … tables (… rows); the previous rows are in payments_pre_restore_…`.
5. Start the host again (activate the revision), smoke test (step 5 above).
6. What is still different, and what to do:
   - Rows the module wrote **itself** after T through the API (a payment taken, a refund) are gone from it, but other modules saw their events. Compare with the backup schema: `select * from payments_pre_restore_<ts>.payments where created_at > '<T>'` and enter them again, or repair with the developer.
   - Outbox rows that were unsent at T are sent again; consumers drop the duplicates (inbox).
   - Events the module published after T are still on the topics; other modules keep them.
7. After 7 days, when nobody needs it: `drop schema payments_pre_restore_<ts> cascade;` (as the host identity, from a job or the Entra admin), and delete the restored server.

Locally, the same command against two databases: `dotnet run --project src/Host/CoffeeShop.Host -- restore-module --module payments --from "Host=localhost;Port=…;Database=restored;…" --apply` (the integration test `RestoreModuleCommandTests` does exactly this for every module).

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

## Monthly restore drill

First working Monday of the month, about 1 hour, by the on-call developer. A GitHub issue *Monthly restore drill* opens itself with this checklist (workflow `restore-drill.yml`). Record each drill in [[docs/go-live/restore-drills|restore drills]].

1. Pick a time T in the last 24 hours and note the row count of `payments.payments` with `created_at <= T` (the Entra admin, or the *Payments* workbook tile).
2. Restore the server to T as `$OLD-drill-<yyyymm>` (step 2). Note how long it took (target: under 1 hour).
3. Dry run of the one-module restore against it (`infra/scripts/restore-module.sh payments <drill server>`): the job logs the restored row count of `payments`; it must match step 1.
4. Delete the drill server: `az postgres flexible-server delete -g $RG -n <drill server> --yes`.
5. Add a row to the restore drill log and close the issue.
