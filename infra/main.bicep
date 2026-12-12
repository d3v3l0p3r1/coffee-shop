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
@description('Custom domains (T32): the API (app.<domain>), the POS/KDS PWA (pos.<domain>) and the back office (admin.<domain>). Empty: the Container Apps host names.')
param customDomain string = ''
param posDomain string = ''
param adminDomain string = ''
@description('Second run, once the DNS records exist and the managed certificates were issued: bind them (SNI).')
param bindCertificate bool = false
@description('PWA images (T32), e.g. <registry>/coffeeshop/pos@sha256:... . The first run may use the public placeholder.')
param posImage string = hostImage
param adminImage string = hostImage
@description('PostgreSQL server name. Empty: psql-coffeeshop-<suffix>. After a point-in-time restore (T34), the restored server, so a deployment keeps the host on it.')
param postgresServerName string = ''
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
@description('Loyalty and customer sign-in (T36): switch the Loyalty module on, and the customer tenant (Entra External ID) authority, e.g. https://<subdomain>.ciamlogin.com/<tenant id>/v2.0, and API audience (printed by infra/entra/setup-customers.sh). Empty authority: customer tokens are refused.')
param enableLoyalty bool = false
param customerAuthority string = ''
param customerApiAudience string = 'api://coffeeshop-customer-api'
@description('PWA origins allowed by CORS (T15). Empty: the two PWA container apps below (their custom domains when set).')
param pwaOrigins array = []
@description('Entra client ids of the SPAs coffeeshop-pos and coffeeshop-admin (printed by infra/entra/setup-entra.sh).')
param entraPosClientId string = ''
param entraAdminClientId string = ''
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

// The PWA hosts only serve static files: their identity can pull images and nothing else.
module webIdentity 'modules/identity.bicep' = {
  name: 'identity-web'
  params: { location: location, tags: tags, name: 'id-coffeeshop-web' }
}

module acr 'modules/acr.bicep' = {
  name: 'acr'
  params: {
    location: location
    tags: tags
    name: 'acrcoffeeshop${suffix}'
    pullPrincipalIds: [ identity.outputs.principalId, webIdentity.outputs.principalId ]
  }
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
    name: empty(postgresServerName) ? 'psql-coffeeshop-${suffix}' : postgresServerName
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
// Public host names (T32): custom domains when set, else <app>.<environment default domain>.
var apiHost = empty(customDomain) ? 'ca-coffeeshop-host.${environment.outputs.defaultDomain}' : customDomain
var posHost = empty(posDomain) ? 'ca-coffeeshop-pos.${environment.outputs.defaultDomain}' : posDomain
var adminHost = empty(adminDomain) ? 'ca-coffeeshop-admin.${environment.outputs.defaultDomain}' : adminDomain

// API surface (T15): trust X-Forwarded-* only from the Container Apps environment's subnet; CORS for the PWAs.
var configuredCorsEnv = [for (origin, i) in pwaOrigins: { name: 'Api__AllowedOrigins__${i}', value: origin }]
var corsEnv = empty(pwaOrigins) ? [
  { name: 'Api__AllowedOrigins__0', value: 'https://${posHost}' }
  { name: 'Api__AllowedOrigins__1', value: 'https://${adminHost}' }
] : configuredCorsEnv
var apiEnv = concat([
  { name: 'Api__KnownNetworks__0', value: network.outputs.acaSubnetPrefix }
], corsEnv)
var customerEnv = concat([
  { name: 'Modules__Loyalty__Enabled', value: string(enableLoyalty) }
], empty(customerAuthority) ? [] : [
  { name: 'Security__Customers__Authority', value: customerAuthority }
  { name: 'Security__Customers__Audiences__0', value: customerApiAudience }
])
var hostEnv = concat(entraEnv, customerEnv, apiEnv, [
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

// The PWAs (T32): static hosts with their own origins (the Entra SPA redirect URIs and the API's CORS list name them).
// They scale on HTTP only; the tablets run the PWA from its service-worker cache.
var pwaAuth = [
  { name: 'Auth__Mode', value: 'Entra' }
  { name: 'Auth__Authority', value: '${az.environment().authentication.loginEndpoint}${tenant().tenantId}' }
  { name: 'Auth__Scope', value: '${entraApiAudience}/access' }
]
var pwas = [
  { name: 'ca-coffeeshop-pos', section: 'Pos', image: posImage, domain: posDomain, clientId: entraPosClientId }
  { name: 'ca-coffeeshop-admin', section: 'Admin', image: adminImage, domain: adminDomain, clientId: entraAdminClientId }
]

module pwaApps 'modules/app.bicep' = [for pwa in pwas: {
  name: 'app-${pwa.section}'
  params: {
    location: location
    tags: tags
    name: pwa.name
    environmentId: environment.outputs.id
    identityId: webIdentity.outputs.id
    identityClientId: webIdentity.outputs.clientId
    registryServer: acr.outputs.loginServer
    image: pwa.image
    cpu: '0.25'
    memory: '0.5Gi'
    env: concat([
      { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
      { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: monitoring.outputs.appInsightsConnectionString }
      { name: '${pwa.section}__ApiBaseUrl', value: 'https://${apiHost}/' }
      { name: '${pwa.section}__Auth__ClientId', value: pwa.clientId }
    ], map(pwaAuth, e => { name: '${pwa.section}__${e.name}', value: e.value }))
    enableProbes: enableProbes
    warmDuringOpeningHours: false
    revisionsMode: 'Single'
    customDomain: pwa.domain
    bindCertificate: bindCertificate
  }
}]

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
output posFqdn string = pwaApps[0].outputs.fqdn
output adminFqdn string = pwaApps[1].outputs.fqdn
output posCustomDomainVerificationId string = pwaApps[0].outputs.customDomainVerificationId
output adminCustomDomainVerificationId string = pwaApps[1].outputs.customDomainVerificationId
output customDomainVerificationId string = hostApp.outputs.customDomainVerificationId
output registry string = acr.outputs.loginServer
output postgresServer string = postgres.outputs.name
output postgresFqdn string = postgres.outputs.fqdn
output hostIdentityName string = identity.outputs.name
output eventHubsBootstrapServers string = eventHubs.outputs.bootstrapServers
output migrateJob string = migrateJob.outputs.name
output bootstrapJob string = bootstrapJob.outputs.name
output workbookId string = workbook.outputs.id
