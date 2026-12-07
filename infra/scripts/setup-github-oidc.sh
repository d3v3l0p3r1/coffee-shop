#!/usr/bin/env bash
# One-time: lets the Deploy workflow sign in to Azure with OIDC (no secrets in GitHub). Run as the subscription owner
# after the first `az deployment group create` (T11). Prints the repository variables to set.
#   infra/scripts/setup-github-oidc.sh <resource group> [owner/repo]
set -euo pipefail

RG=${1:?resource group, e.g. rg-coffeeshop-prod}
REPO=${2:-d3v3l0p3r1/coffee-shop}
APP_NAME=gh-coffeeshop-deploy

SUBSCRIPTION=$(az account show --query id -o tsv)
TENANT=$(az account show --query tenantId -o tsv)
ACR=$(az acr list -g "$RG" --query "[0].name" -o tsv)

APP_ID=$(az ad app list --display-name "$APP_NAME" --query "[0].appId" -o tsv)
if [ -z "$APP_ID" ]; then
  APP_ID=$(az ad app create --display-name "$APP_NAME" --query appId -o tsv)
fi
az ad sp show --id "$APP_ID" >/dev/null 2>&1 || az ad sp create --id "$APP_ID" >/dev/null
SP=$(az ad sp show --id "$APP_ID" --query id -o tsv)

# Subjects: main branch (image, migrate, candidate jobs) and the two environments of the promote job.
for subject in "ref:refs/heads/main" "environment:prod" "environment:prod-auto"; do
  name=$(echo "$subject" | tr ':/' '--')
  if ! az ad app federated-credential list --id "$APP_ID" --query "[?name=='$name']" -o tsv | grep -q .; then
    az ad app federated-credential create --id "$APP_ID" --parameters "{
      \"name\": \"$name\",
      \"issuer\": \"https://token.actions.githubusercontent.com\",
      \"subject\": \"repo:$REPO:$subject\",
      \"audiences\": [\"api://AzureADTokenExchange\"]
    }" >/dev/null
  fi
done

RG_ID=$(az group show -n "$RG" --query id -o tsv)
ACR_ID=$(az acr show -n "$ACR" --query id -o tsv)
az role assignment create --assignee-object-id "$SP" --assignee-principal-type ServicePrincipal --role Contributor --scope "$RG_ID" -o none
az role assignment create --assignee-object-id "$SP" --assignee-principal-type ServicePrincipal --role AcrPush --scope "$ACR_ID" -o none

cat <<VARS
Set these repository variables (Settings > Secrets and variables > Actions > Variables), not secrets:
  AZURE_CLIENT_ID=$APP_ID
  AZURE_TENANT_ID=$TENANT
  AZURE_SUBSCRIPTION_ID=$SUBSCRIPTION
  AZURE_RESOURCE_GROUP=$RG
  ACR_NAME=$ACR
  GO_LIVE=false
Create the GitHub environments: prod-auto (no rules) and prod (required reviewer: the owner).
VARS
