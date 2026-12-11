#!/usr/bin/env bash
# Decides which test projects a pull request runs (T10).
#   plan-tests.sh <base sha> <head sha>      (or: plan-tests.sh --files <file with changed paths>)
# Writes to $GITHUB_OUTPUT (or stdout):
#   integration=<space-separated test projects>  run_integration=true|false
#   run_contracts=true|false   run_infra=true|false
# Rules:
#   - BuildingBlocks, Host, AppHost, ServiceDefaults, tests/Integration, build files or this workflow → everything.
#   - A module change → that module's tests, the tests of every module that references its .Contracts,
#     and the host tests (the host composes all modules). Other modules' tests do not run.
#   - Any other code change under src/ (a module, the PWAs) → also the end-to-end suite on the AppHost (T33:
#     the 7 counter scenarios and the Kafka-outage and host-kill checks, about 5 minutes).
#   - Docs-only changes → no integration tests.
set -euo pipefail

if [[ "${1:-}" == "--files" ]]; then
  changed=$(cat "$2")
else
  changed=$(git diff --name-only "$1"..."$2")
fi

out() { if [[ -n "${GITHUB_OUTPUT:-}" ]]; then echo "$1" >> "$GITHUB_OUTPUT"; else echo "$1"; fi; }

all_integration=$(ls tests/Integration/*/*.csproj | sort)
module_tests() { ls src/Modules/"$1"/CoffeeShop."$1".Tests/*.csproj 2>/dev/null || true; }

everything=false
if grep -qE '^(src/BuildingBlocks/|src/Host/|src/AppHost/|src/ServiceDefaults/|tests/Integration/|Directory\.Build\.props|Directory\.Packages\.props|global\.json|CoffeeShop\.slnx|\.editorconfig|\.github/workflows/pr\.yml|\.github/scripts/)' <<< "$changed"; then
  everything=true
fi

projects=""
if [[ "$everything" == true ]]; then
  projects="$all_integration"
  for dir in src/Modules/*/; do projects+=$'\n'"$(module_tests "$(basename "$dir")")"; done
else
  modules=$(sed -nE 's#^src/Modules/([^/]+)/.*#\1#p' <<< "$changed" | sort -u)
  affected="$modules"
  for module in $modules; do
    # modules whose implementation or test projects reference this module's contracts
    dependants=$(grep -lE "CoffeeShop\.${module}\.Contracts\.csproj" src/Modules/*/*/*.csproj 2>/dev/null \
      | sed -nE 's#^src/Modules/([^/]+)/.*#\1#p' || true)
    affected+=$'\n'"$dependants"
  done
  for module in $(sort -u <<< "$affected"); do projects+=$'\n'"$(module_tests "$module")"; done
  # the host composes all modules; its TopologyTests check infra/topics.json against the code
  if [[ -n "$modules" ]] || grep -q '^infra/topics\.json$' <<< "$changed"; then
    projects+=$'\n'"tests/Integration/CoffeeShop.Host.Tests/CoffeeShop.Host.Tests.csproj"
  fi
fi

# T33: end-to-end scenarios on every code change in src/ (README notes alone do not count)
if grep -E '^src/' <<< "$changed" | grep -qvE '\.md$'; then
  projects+=$'\n'"tests/Integration/CoffeeShop.AppHost.Tests/CoffeeShop.AppHost.Tests.csproj"
fi

projects=$(grep -v '^$' <<< "$projects" | sort -u | tr '\n' ' ' | sed 's/ $//' || true)
out "integration=$projects"
out "run_integration=$([[ -n "$projects" ]] && echo true || echo false)"

if grep -qE '^infra/' <<< "$changed" || grep -qE '^\.github/(workflows/pr\.yml|scripts/)' <<< "$changed"; then
  out "run_infra=true"
else
  out "run_infra=false"
fi

if [[ "$everything" == true ]] || grep -qE '^(src/Modules/[^/]+/CoffeeShop\.[^/]+\.Contracts/|src/BuildingBlocks/CoffeeShop\.Messaging\.Abstractions/|tests/Contracts/)' <<< "$changed"; then
  out "run_contracts=true"
else
  out "run_contracts=false"
fi
