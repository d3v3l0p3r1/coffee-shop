# T12 · Continuous deployment, image build and migration job

**Phase:** 1 · **Estimate:** M

## Goal
Merging to `main` builds **one** container image for `CoffeeShop.Host` (the PWAs are inside it), pushes it to ACR, runs all module migrations as one Container Apps Job, creates a new revision **with 0% traffic**, smoke-tests it on its own revision URL, and then switches traffic: automatically before go-live, after a manual approval once the shop is live. GitHub authenticates to Azure through OIDC (no stored cloud secrets). There is only one Azure environment (D13), so the revision check replaces a staging environment.

## Plan refs
§14 (pipeline, rollback, expand/migrate/contract), §10 secrets (OIDC), §6 (migrations as a separate job), §16 (no Azure dev environment).

## Depends on
T06 (migrate command), T10, T11.

## Scope
**In:** `deploy.yml` workflow; Entra app registration with federated credentials; image build via SDK; migration job; revision deployment with 0% traffic; smoke test; traffic switch with approval gate; rollback procedure.
**Out:** per-module pipelines (only after an extraction, T44).

## Design

### Identity
Entra app `gh-coffeeshop-deploy` with federated credentials for `repo:d3v3l0p3r1/coffee-shop:ref:refs/heads/main` and `repo:d3v3l0p3r1/coffee-shop:environment:prod`. Roles: `AcrPush` on ACR; `Contributor` on `rg-coffeeshop-prod`.

### `deploy.yml` (on push to `main`, skip if only `docs/**` changed)
1. Build the host image: `dotnet publish src/Host/CoffeeShop.Host -c Release /t:PublishContainer -p:ContainerRegistry=<acr>.azurecr.io -p:ContainerRepository=coffeeshop/host -p:ContainerImageTags='"<sha>"'`. Base `mcr.microsoft.com/dotnet/aspnet:10.0` (chiseled where possible), non-root. The Blazor PWAs are published into the host's `wwwroot`.
2. Scan the image (Trivy, fail on Critical).
3. **Migrations:** set the job image to `coffeeshop/host@<digest>`, start `job-coffeeshop-migrate`, wait; fail the pipeline on error. Migrations are backward compatible, so the current revision keeps working.
4. **New revision, no traffic:** `az containerapp update --image ...@<digest> --revision-suffix <sha7>` with traffic kept on the current revision; label the new one `candidate`.
5. **Smoke test on the candidate URL** (`https://ca-coffeeshop-host---candidate.<env-domain>`): `/health` = 200, each module's `/api/<module>/_ping` = 200, POS page loads, one quote call returns totals. Before go-live, also run the T13 walking-skeleton flow.
6. **Traffic switch:**
   - before go-live (`GO_LIVE=false` repo variable): automatic, 100% to the candidate;
   - after go-live: job waits for **GitHub environment `prod` approval** (the owner), then 100% to the candidate. Recommended: approve outside opening hours.
7. Keep the previous revision active for 24 h for instant rollback, then deactivate it.
8. Job summary: digest, revision, smoke-test results.

### Migration rules (expand → migrate → contract)
- Backward compatible with the running revision: add columns nullable or with defaults; never drop or rename in the same release that stops using a column. `docs/runbooks/db-migrations.md`.
- A migration touches only its own module's schema (T05/T06).
- PR template checkbox: "migration is backward compatible".

### Rollback
`az containerapp ingress traffic set -n ca-coffeeshop-host --revision-weight <previous>=100`. Runbook `docs/runbooks/rollback.md`.

## Acceptance criteria
1. A merge builds one host image tagged with the commit SHA and deploys it by digest as a new revision with 0% traffic.
2. A failing smoke test leaves all traffic on the previous revision and marks the workflow failed.
3. A failing migration stops the deploy; the old revision keeps serving.
4. After `GO_LIVE=true`, traffic moves only after the owner approves in GitHub.
5. No Azure credentials in GitHub secrets (only client id, tenant id, subscription id as variables).
6. Merge-to-candidate-ready < 15 minutes; the scaffold `Dockerfile` is deleted.

## Tests
Run the workflow for a no-op change, a deliberate failing smoke test and a deliberate failing migration (revert afterwards).
