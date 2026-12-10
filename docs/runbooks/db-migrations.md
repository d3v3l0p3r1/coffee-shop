# Runbook: database migrations

Every deploy runs `job-coffeeshop-migrate` (`CoffeeShop.Host migrate`) **before** the new revision gets traffic, while the old revision keeps serving. So every migration must work with the code that is running now.

## Rules (expand → migrate → contract)

1. **Expand:** add tables, nullable columns or columns with defaults, new indexes (`CREATE INDEX CONCURRENTLY` through raw SQL for big tables). Ship the code that writes both old and new shape.
2. **Migrate:** backfill data in a later release (a migration or a one-off job), never in the same step that needs it.
3. **Contract:** drop or rename only in a release after the one that stopped using the column. A rename is add + copy + drop over three releases.
- A migration touches only its own module's schema (enforced by the search path and the architecture tests).
- No `DROP`, `RENAME` or type change of a column still read by the running revision. Changing a column type needs an explicit `USING` (see the Ordering `EventContracts` migration).
- Keep migrations small; the job has a 15 minute timeout.

## Create and test

```bash
dotnet ef migrations add <Name> --project src/Modules/<M>/CoffeeShop.<M> --startup-project src/Host/CoffeeShop.Host \
  --context <M>DbContext --output-dir Persistence/Migrations
dotnet run --project src/Host/CoffeeShop.Host -- migrate --module <m>   # against Aspire's Postgres
```

`MigrateCommandTests` apply all migrations to an empty database in CI.

## When the migration job fails

The deploy stops before the new revision gets traffic; production keeps running the old revision. Read the logs:

```bash
az containerapp job execution list -n job-coffeeshop-migrate -g rg-coffeeshop-prod -o table
az containerapp job logs show -n job-coffeeshop-migrate -g rg-coffeeshop-prod --execution <name> --container main
```

EF applies each migration in a transaction, so a failed migration leaves no half-applied change. Fix forward with a new commit.

## Rollback

Never roll a migration back by hand. The previous revision runs on the expanded schema ([[docs/runbooks/rollback|rollback]]); data damaged by a migration is a fix-forward migration or, as a last resort, a [[docs/runbooks/postgres-pitr-restore|point-in-time restore]].

## Who to call

On-call developer. See [[docs/runbooks/README#Who to call|contacts]].
