#!/usr/bin/env bash
# Restores ONE module's schema from a point-in-time restored server into the live database (T34), by starting the
# migrate job (host image, host identity, inside the VNet) with the `restore-module` command instead of `migrate`.
# Runbook: docs/runbooks/postgres-pitr-restore.md ("One module only").
#
#   infra/scripts/restore-module.sh <module> <restored server name> [<restore time, UTC ISO 8601>] [--apply]
#
# Without --apply it only logs row counts per table (restored vs live). With a restore time it also rewinds the
# module's Kafka consumer group to that time (the host must be stopped). Override RG / JOB if they differ.
set -euo pipefail

if [[ $# -lt 2 ]]; then
  sed -n '2,9p' "$0"
  exit 2
fi

MODULE=$1
RESTORED=$2
TIME=${3:-}
APPLY=${4:-}
if [[ $TIME == --apply ]]; then
  TIME=''
  APPLY=--apply
fi

RG=${RG:-rg-coffeeshop-prod}
JOB=${JOB:-job-coffeeshop-migrate}

FQDN=$(az postgres flexible-server show -g "$RG" -n "$RESTORED" --query fullyQualifiedDomainName -o tsv)
IMAGE=$(az containerapp job show -n "$JOB" -g "$RG" --query 'properties.template.containers[0].image' -o tsv)
# The job's own settings (no secrets: Entra auth everywhere), passed again because a start with overrides replaces them.
mapfile -t ENV_VARS < <(az containerapp job show -n "$JOB" -g "$RG" \
  --query 'properties.template.containers[0].env[?value != null].[name, value]' -o tsv | tr '\t' '=')
LIVE=$(printf '%s\n' "${ENV_VARS[@]}" | sed -n 's/^ConnectionStrings__coffeeshop=//p')
if [[ -z $LIVE ]]; then
  echo "The job $JOB has no ConnectionStrings__coffeeshop" >&2
  exit 1
fi

# Same database, user and TLS settings, other host.
FROM=$(sed -E "s/Host=[^;]+/Host=$FQDN/" <<<"$LIVE")

ARGS=(restore-module --module "$MODULE" --from "$FROM")
[[ -n $TIME ]] && ARGS+=(--rewind-consumers-to "$TIME")
[[ -n $APPLY ]] && ARGS+=(--apply)

echo "Starting $JOB: ${ARGS[*]}"
az containerapp job start -n "$JOB" -g "$RG" --container-name main --image "$IMAGE" \
  --env-vars "${ENV_VARS[@]}" --args "${ARGS[@]}" --query name -o tsv

cat <<EOF
Follow it (exit code 0 = done, 1 = failed, 2 = usage):
  az containerapp job execution list -n $JOB -g $RG --query "[0].{name:name, status:properties.status}" -o table
Logs (Log Analytics, ContainerAppConsoleLogs_CL): ContainerJobName_s == "$JOB", newest first.
EOF
