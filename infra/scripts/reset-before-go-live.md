# Reset test data before go-live (once, in T35)

The single Azure environment is used for integration testing until the first sale. Before opening:

1. **Stop traffic:** scale the host to 0 (`az containerapp update -n ca-coffeeshop-host -g rg-coffeeshop-prod --min-replicas 0 --max-replicas 0`) and wait until no replica runs.
2. **Database:** connect from inside the VNet (bootstrap job identity or a temporary jump container) and drop the module schemas:
   ```sql
   DROP SCHEMA catalog, ordering, payments, inventory, loyalty CASCADE;   -- every module schema
   ```
   Then run the migration job: `az containerapp job start -n job-coffeeshop-migrate -g rg-coffeeshop-prod`.
3. **Kafka:** topics keep 7 days of test events. For every module consumer group, move offsets to the end so no test event is processed after go-live. Either wait 7 days with the host stopped, or reset offsets with the Kafka CLI against the Event Hubs endpoint (`kafka-consumer-groups --reset-offsets --to-latest --all-topics --group <module> --execute`, OAUTHBEARER with an Entra identity that has *Azure Event Hubs Data Receiver*), for `catalog`, `ordering`, `payments`, `barista`, `inventory`, `loyalty`, `notifications`.
4. **Blobs:** delete the contents of `receipts` and `exports`; keep `menu-images` if the menu is final.
5. **Monitoring:** note the reset time; old test telemetry ages out in 30 days.
6. Restore scaling (`--min-replicas 0 --max-replicas 1`, the cron rule is in the template) and smoke-test an order end to end.
