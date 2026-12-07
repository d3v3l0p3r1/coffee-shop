<!-- Title: conventional commit, scope = module, e.g. `feat(ordering): add order cancellation` -->

## What and why

## Task
Implements `Txx` ([spec](../docs/plan/tasks/)).

## Acceptance criteria
- [ ] 1.
- [ ] 2.

## How it was tested

## Checklist
- [ ] Module rules kept (no reference to another module's implementation project)
- [ ] Events only through the outbox; handlers idempotent with a test
- [ ] Module `README.md` updated (endpoints, events, config)
- [ ] No secrets in code or config
- [ ] Migration is backward compatible with the running revision (expand → migrate → contract, `docs/runbooks/db-migrations.md`), or no migration
