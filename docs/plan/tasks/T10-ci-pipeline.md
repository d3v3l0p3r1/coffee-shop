# T10 · CI pipeline (pull requests)

**Phase:** 1 · **Estimate:** S–M

## Goal
Every pull request is built, checked, tested and scanned automatically, so that `main` stays releasable.

## Plan refs
§12 (standards, path filters), §13 (test levels), §14 pipeline step 1, §10 OWASP (CodeQL, dependency, secret scanning).

## Depends on
T04. Extends as T05–T09 add tests.

## Scope
**In:** `.github/workflows/pr.yml`; caching; test reports; security scanning; conventional-commit check; path filters.
**Out:** image build and deploy (T12).

## Design

### Workflow `pr.yml` (on `pull_request` to `main`)
| Job | Steps | Runs when |
|---|---|---|
| `build` | checkout, `setup-dotnet` (from `global.json`), NuGet cache, `dotnet restore`, `dotnet build -c Release --no-restore`, `dotnet format --verify-no-changes` | always |
| `unit` | `dotnet test --filter Category!=Integration` with TRX + coverage (`coverlet`/`Microsoft.Testing.Platform` coverage) | always |
| `integration` | `dotnet test --filter Category=Integration` (Testcontainers needs Docker; `ubuntu-latest` has it) | changed paths in `src/**`, `tests/**` |
| `contracts` | contract compatibility tests (T07) | changes in `src/BuildingBlocks/CoffeeShop.Contracts/**` or `tests/Contracts/**` |
| `codeql` | CodeQL for C# | always (or weekly + PR on `src/**`) |
| `deps` | `dotnet list package --vulnerable --include-transitive` → fail on High/Critical; GitHub dependency review action | always |
| `commits` | conventional commit check on PR title (squash merge uses the title) | always |

- Path filters (`dorny/paths-filter` or native `paths`) so a change in one module runs that module's tests plus the tests of modules that reference its `.Contracts`. Changes in `BuildingBlocks/**` or `src/Host/**` run everything.
- **Architecture tests** (`tests/Architecture`, T05) run on every PR in the `unit` job and are a required check.
- Test results published as a PR check summary; coverage summary comment for domain projects (target ≥ 80% on domain code, §13 — reported, not blocking at first).
- Secret scanning + push protection enabled in repo settings.
- Concurrency group per PR, cancel in progress.
- Required checks for branch protection: `build`, `unit`, `integration`, `contracts` (when triggered), `deps`.

## Acceptance criteria
1. A PR with a formatting error fails `build`.
2. A PR with a failing integration test fails `integration`.
3. A PR that changes only `src/Services/Catalog/**` does not run Payments integration tests.
4. A PR introducing a package with a known High vulnerability fails `deps`.
5. Typical PR feedback time < 10 minutes.
6. The scaffold's `ci.yml` is replaced.

## Tests
Demonstrate criteria 1–4 with throwaway PRs (link them in the task PR).
