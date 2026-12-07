# T12 · Continuous deployment to Dev, image build and migration job

**Phase:** 1 · **Estimate:** M

## Goal
Merging to `main` builds **one** container image for `CoffeeShop.Host` (plus the PWA static host), pushes it to ACR, runs all module migrations as one Container Apps Job, and deploys the new revision to Dev, with GitHub authenticating to Azure through OIDC (no stored cloud secrets). The same workflow promotes the same image digest to Prod on a release tag (enabled in T32).

## Plan refs
§14 (pipeline steps 2–4, rollback, expand/migrate/contract), §10 secrets (OIDC), §6 (migrations as a separate job).

## Depends on
T06 (migrate command), T10, T11.

## Scope
**In:** `main.yml` and `release.yml` workflows; Entra app registration with federated credentials; image build via SDK; migration job; deployment; smoke test; rollback procedure.
**Out:** Prod resources (T32). Per-module pipelines (only after an extraction, T44).

## Design

### Identity
- Entra app `gh-coffeeshop-deploy` with federated credentials for `repo:<org>/coffee-shop:ref:refs/heads/main` (Dev) and `repo:<org>/coffee-shop:environment:prod` (Prod).
- Roles: `AcrPush` on ACR; `Contributor` on `rg-coffeeshop-dev` (later prod RG).

### `main.yml` (on push to `main`)
1. Skip if only `docs/**` changed.
2. Build the host image: `dotnet publish src/Host/CoffeeShop.Host -c Release /t:PublishContainer -p:ContainerRegistry=<acr>.azurecr.io -p:ContainerRepository=coffeeshop/host -p:ContainerImageTags='"<sha>"'`. Base image `mcr.microsoft.com/dotnet/aspnet:10.0` (chiseled variant where possible), non-root. Same for `coffeeshop/web` if `src/Web/**` changed.
3. Scan images (Trivy, fail on Critical).
4. **Migrations:** update the job image to `coffeeshop/host@<digest>` and start `job-coffeeshop-migrate-dev` (`args: ["migrate"]`); wait for success; fail the pipeline if it fails.
5. Deploy: `az containerapp update -n ca-coffeeshop-host-dev --image <acr>/coffeeshop/host@<digest>` (by digest). Single-revision mode in Dev.
6. Smoke test: `GET https://<host-dev>/health` → 200 within 3 min; then `GET /api/<module>/_ping` for each enabled module (tiny anonymous endpoint per module, Dev only).
7. Write a deployment summary (digest, revision) to the job summary and `deployments.json` artifact (used by release promotion).

### `release.yml` (on tag `v*`) — wired now, active after T32
Reads the digest of the tagged commit, requires GitHub environment `prod` approval, runs the migration job, deploys to Prod in **multiple-revision mode** with 100% traffic to the new revision after health passes, keeps the previous revision for rollback.

### Migration rules (expand → migrate → contract)
- A migration must be backward compatible with the running version: add columns nullable or with defaults; never drop or rename in the same release that stops using a column. `docs/runbooks/db-migrations.md`.
- A migration touches only its own module's schema (architecture rule, T05/T06).
- PR template checkbox: "migration is backward compatible".

### Rollback
`az containerapp ingress traffic set -n ca-coffeeshop-host-prod --revision-weight <previous>=100`. Runbook `docs/runbooks/rollback.md`.

## Acceptance criteria
1. A merge builds one host image tagged with the commit SHA and deploys it by digest.
2. No Azure credentials in GitHub secrets (only client id, tenant id, subscription id as variables).
3. The migration job runs before the revision updates; a failing migration stops the deploy and leaves the old revision serving.
4. Smoke test failure marks the workflow failed.
5. Merge-to-running-in-Dev < 15 minutes.
6. The scaffold `Dockerfile` is deleted.

## Tests
Run the workflow for a no-op change and for a deliberate failing migration (revert afterwards).
