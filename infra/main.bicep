// Coffee shop: the single Azure environment (prod), resource group scope (plan §9, task T11).
//   az deployment group create -g rg-coffeeshop-prod -p main.bicepparam
// No secrets: every service uses the host's managed identity (Entra ID); Postgres, Event Hubs and Storage
// have password / local / shared-key auth disabled.
targetScope = 'resourceGroup'

param location string = resourceGroup().location
@description('Owner e-mail for budget and monitoring alerts.')
param ownerEmail string
@description('Entra object id and UPN (or group name) of the PostgreSQL Entra administrator.')
param postgresAdminObjectId string
param postgresAdminPrincipalName string
@allowed([ 'User', 'Group', 'ServicePrincipal' ])
param postgresAdminPrincipalType string = 'User'
@description('Host image, e.g. acrxxxx.azurecr.io/coffeeshop-host@sha256:... . T12 deploys new images; the first run may use a public placeholder with enableProbes=false.')
param hostImage string
param enableProbes bool = true
param timeZone string = 'America/New_York'
param scaleUpCron string = '30 6 * * *'
param scaleDownCron string = '30 21 * * *'
param customDomain string = ''
param bindCertificate bool = false
@description('Turn off only if Event Hubs Standard rejects the idempotent producer (T08 open point).')
param kafkaIdempotence bool = true
@description('First day of the month the budget starts, yyyy-MM-01. Keep it fixed so re-runs are no-ops.')
param budgetStartDate string
param budgetAmount int = 100
param deployBudget bool = true
@description('Entra staff sign-in (T14): application id URI and client id of coffeeshop-api, and the claim that carries the store (printed by infra/entra/setup-entra.sh).')
param entraApiAudience string = 'api://coffeeshop-api'
param entraApiClientId string = ''
param entraStoreIdClaim string = 'store_id'
@description('PWA origins allowed by CORS (T15), e.g. https://pos.myshop.com. Empty until the PWAs exist (T20, T22, T37).')
param pwaOrigins array = []
@description('Alerts (T31): on-call mobile for SMS (US digits) and a Teams Workflows webhook URL; empty turns each off.')
param oncallPhone string = ''
@secure()
param teamsWebhookUrl string = ''
@description('Windows name of timeZone, used by the alert processing rule that mutes night-time alerts.')
param alertTimeZone string = 'Eastern Standard Time'
@allowed([ 300, 600, 900 ])
param availabilityFrequency int = 600

var tags = { env: 'prod', app: 'coffeeshop', owner: ownerEmail }
var suffix = take(uniqueString(resourceGroup().id), 6)

module monitoring 'modules/monitoring.bicep' = {
  name: 'monitoring'
  params: { location: location, tags: tags, alertEmail: ownerEmail, oncallPhone: oncallPhone, teamsWebhookUrl: teamsWebhookUrl }
}

module network 'modules/network.bicep' = {
  name: 'network'
  params: { location: location, tags: tags }
}

module identity 'modules/identity.bicep' = {
  name: 'identity'
  params: { location: location, tags: tags }
}

// Postgres Entra administrator used only by the bootstrap job (Postgres is reachable only inside the VNet).
module pgAdminIdentity 'modules/identity.bicep' = {
  name: 'identity-pgadmin'
  params: { location: location, tags: tags, name: 'id-coffeeshop-pgadmin' }
}

module acr 'modules/acr.bicep' = {
  name: 'acr'
  params: { location: location, tags: tags, name: 'acrcoffeeshop${suffix}', pullPrincipalId: identity.outputs.principalId }
}

module eventHubs 'modules/eventhubs.bicep' = {
  name: 'eventhubs'
  params: { location: location, tags: tags, name: 'evhns-coffeeshop-${suffix}', senderReceiverPrincipalIds: [ identity.outputs.principalId ] }
}

module postgres 'modules/postgres.bicep' = {
  name: 'postgres'
  params: {
    location: location
    tags: tags
    name: 'psql-coffeeshop-${suffix}'
    subnetId: network.outputs.pgSubnetId
    privateDnsZoneId: network.outputs.pgDnsZoneId
    adminObjectId: postgresAdminObjectId
    adminPrincipalName: postgresAdminPrincipalName
    adminPrincipalType: postgresAdminPrincipalType
    bootstrapIdentityPrincipalId: pgAdminIdentity.outputs.principalId
    bootstrapIdentityName: pgAdminIdentity.outputs.name
  }
}

module keyVault 'modules/keyvault.bicep' = {
  name: 'keyvault'
  params: { location: location, tags: tags, name: 'kv-coffeeshop-${suffix}', hostPrincipalId: identity.outputs.principalId }
}

module storage 'modules/storage.bicep' = {
  name: 'storage'
  params: { location: location, tags: tags, name: 'stcoffeeshop${suffix}', hostPrincipalId: identity.outputs.principalId }
}

module comms 'modules/comms.bicep' = {
  name: 'comms'
  params: { tags: tags, hostPrincipalId: identity.outputs.principalId }
}

resource logs 'Microsoft.OperationalInsights/workspaces@2023-09-01' existing = {
  name: 'log-coffeeshop'
}

module environment 'modules/containerapps-env.bicep' = {
  name: 'containerapps-env'
  params: {
    location: location
    tags: tags
    subnetId: network.outputs.acaSubnetId
    workspaceCustomerId: monitoring.outputs.workspaceCustomerId
    workspaceSharedKey: logs.listKeys().primarySharedKey
  }
}

// Settings shared by the app and the migration job. No secrets: Entra tokens for Postgres and Kafka.
var entraEnv = concat([
  { name: 'Security__Entra__TenantId', value: tenant().tenantId }
  { name: 'Security__Entra__StoreIdClaim', value: entraStoreIdClaim }
  { name: 'Security__Entra__Audiences__0', value: entraApiAudience }
], empty(entraApiClientId) ? [] : [
  { name: 'Security__Entra__Audiences__1', value: entraApiClientId }
])
// API surface (T15): trust X-Forwarded-* only from the Container Apps environment's subnet; CORS for the PWAs.
var corsEnv = [for (origin, i) in pwaOrigins: { name: 'Api__AllowedOrigins__${i}', value: origin }]
var apiEnv = concat([
  { name: 'Api__KnownNetworks__0', value: network.outputs.acaSubnetPrefix }
], corsEnv)
var hostEnv = concat(entraEnv, apiEnv, [
  { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
  { name: 'ConnectionStrings__coffeeshop', value: 'Host=${postgres.outputs.fqdn};Database=coffeeshop;Username=${identity.outputs.name};Ssl Mode=Require' }
  { name: 'Postgres__EntraAuth', value: 'true' }
  { name: 'Kafka__BootstrapServers', value: eventHubs.outputs.bootstrapServers }
  { name: 'Kafka__Auth', value: 'EntraId' }
  { name: 'Kafka__EnableIdempotence', value: string(kafkaIdempotence) }
  { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: monitoring.outputs.appInsightsConnectionString }
  { name: 'KeyVault__Uri', value: keyVault.outputs.uri }
  { name: 'Storage__BlobEndpoint', value: storage.outputs.blobEndpoint }
  { name: 'Email__Endpoint', value: comms.outputs.endpoint }
  { name: 'Email__Sender', value: comms.outputs.senderAddress }
])

module hostApp 'modules/app.bicep' = {
  name: 'app-host'
  params: {
    location: location
    tags: tags
    name: 'ca-coffeeshop-host'
    environmentId: environment.outputs.id
    identityId: identity.outputs.id
    identityClientId: identity.outputs.clientId
    registryServer: acr.outputs.loginServer
    image: hostImage
    env: hostEnv
    enableProbes: enableProbes
    timeZone: timeZone
    scaleUpCron: scaleUpCron
    scaleDownCron: scaleDownCron
    customDomain: customDomain
    bindCertificate: bindCertificate
  }
}

module migrateJob 'modules/job.bicep' = {
  name: 'job-migrate'
  params: {
    location: location
    tags: tags
    name: 'job-coffeeshop-migrate'
    environmentId: environment.outputs.id
    identityId: identity.outputs.id
    identityClientId: identity.outputs.clientId
    registryIdentityId: identity.outputs.id
    registryServer: acr.outputs.loginServer
    image: hostImage
    args: [ 'migrate' ]
    env: hostEnv
  }
}

// Run once after the first provision: az containerapp job start -n job-coffeeshop-pg-bootstrap -g <rg>
module bootstrapJob 'modules/job.bicep' = {
  name: 'job-pg-bootstrap'
  params: {
    location: location
    tags: tags
    name: 'job-coffeeshop-pg-bootstrap'
    environmentId: environment.outputs.id
    identityId: pgAdminIdentity.outputs.id
    identityClientId: pgAdminIdentity.outputs.clientId
    registryIdentityId: identity.outputs.id
    registryServer: acr.outputs.loginServer
    image: hostImage
    args: [ 'bootstrap-db', '--principal', identity.outputs.name ]
    env: [
      { name: 'ConnectionStrings__coffeeshop', value: 'Host=${postgres.outputs.fqdn};Database=postgres;Username=${pgAdminIdentity.outputs.name};Ssl Mode=Require' }
      { name: 'Postgres__EntraAuth', value: 'true' }
    ]
  }
}

// Dashboard and alerts (T31). Night = from the scale-down cron to the scale-up cron (minute hour * * *).
var cronTime = [for cron in [ scaleDownCron, scaleUpCron ]: '${padLeft(split(cron, ' ')[1], 2, '0')}:${padLeft(split(cron, ' ')[0], 2, '0')}:00']

module workbook 'modules/workbook.bicep' = {
  name: 'workbook'
  params: {
    location: location
    tags: tags
    workspaceId: monitoring.outputs.workspaceId
    postgresServerId: postgres.outputs.id
    eventHubsNamespaceId: eventHubs.outputs.id
  }
}

module alerts 'modules/alerts.bicep' = {
  name: 'alerts'
  params: {
    location: location
    tags: tags
    workspaceId: monitoring.outputs.workspaceId
    appInsightsId: monitoring.outputs.appInsightsId
    actionGroupId: monitoring.outputs.actionGroupId
    postgresServerId: postgres.outputs.id
    eventHubsNamespaceId: eventHubs.outputs.id
    hostName: empty(customDomain) ? hostApp.outputs.fqdn : customDomain
    quietTimeZone: alertTimeZone
    quietFrom: cronTime[0]
    quietTo: cronTime[1]
    availabilityFrequency: availabilityFrequency
  }
}

module budget 'modules/budget.bicep' = if (deployBudget) {
  name: 'budget'
  scope: subscription()
  params: { amount: budgetAmount, contactEmail: ownerEmail, startDate: budgetStartDate }
}

output hostFqdn string = hostApp.outputs.fqdn
output customDomainVerificationId string = hostApp.outputs.customDomainVerificationId
output registry string = acr.outputs.loginServer
output postgresServer string = postgres.outputs.name
output postgresFqdn string = postgres.outputs.fqdn
output hostIdentityName string = identity.outputs.name
output eventHubsBootstrapServers string = eventHubs.outputs.bootstrapServers
output migrateJob string = migrateJob.outputs.name
output bootstrapJob string = bootstrapJob.outputs.name
output workbookId string = workbook.outputs.id
