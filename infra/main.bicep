// Azure infrastructure for the coffee shop platform.
// Deploy: az deployment group create -g <resource-group> -f infra/main.bicep -p infra/main.bicepparam
targetScope = 'resourceGroup'

@description('Short prefix for resource names, e.g. "cafe".')
@maxLength(8)
param prefix string = 'cafe'

param location string = resourceGroup().location

@description('Container image tag pushed to the registry by CI.')
param imageTag string = 'latest'

@description('Set to false for the first deploy, before any images exist in the registry.')
param deployApps bool = true

param postgresAdminLogin string = 'cafeadmin'
@secure()
param postgresAdminPassword string

var suffix = uniqueString(resourceGroup().id)
var topics = [
  'ordering.order-placed'
  'ordering.order-completed'
  'payments.payment-completed'
  'payments.payment-failed'
  'inventory.stock-low'
  'catalog.menu-item-changed'
]

// ---------- Observability ----------
resource logs 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: '${prefix}-logs-${suffix}'
  location: location
  properties: { sku: { name: 'PerGB2018' }, retentionInDays: 30 }
}

// ---------- Registry + identity for pulling images ----------
resource registry 'Microsoft.ContainerRegistry/registries@2023-07-01' = {
  name: '${prefix}acr${suffix}'
  location: location
  sku: { name: 'Basic' }
  properties: { adminUserEnabled: false }
}

resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: '${prefix}-apps-id'
  location: location
}

resource acrPull 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: registry
  name: guid(registry.id, identity.id, 'acrpull')
  properties: {
    principalId: identity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '7f951dda-4ed3-4680-a7ca-43fe172d538d')
  }
}

// ---------- Messaging: Event Hubs with the Kafka endpoint ----------
resource eventHubs 'Microsoft.EventHub/namespaces@2024-01-01' = {
  name: '${prefix}-events-${suffix}'
  location: location
  sku: { name: 'Standard', tier: 'Standard', capacity: 1 } // Standard is the lowest tier with Kafka support
  properties: { kafkaEnabled: true, minimumTlsVersion: '1.2' }
}

resource hubs 'Microsoft.EventHub/namespaces/eventhubs@2024-01-01' = [for topic in topics: {
  parent: eventHubs
  name: topic // Event Hubs does not auto-create topics, so each one is declared here
  properties: { partitionCount: 4, messageRetentionInDays: 7 }
}]

resource eventHubsAuth 'Microsoft.EventHub/namespaces/authorizationRules@2024-01-01' = {
  parent: eventHubs
  name: 'services'
  properties: { rights: ['Listen', 'Send'] }
}

// ---------- Database: PostgreSQL, one database, schema per module (D8) ----------
// Password auth until T11 switches the host to Entra ID (managed identity).
resource postgres 'Microsoft.DBforPostgreSQL/flexibleServers@2024-08-01' = {
  name: '${prefix}-pg-${suffix}'
  location: location
  sku: { name: 'Standard_B1ms', tier: 'Burstable' }
  properties: {
    version: '17'
    administratorLogin: postgresAdminLogin
    administratorLoginPassword: postgresAdminPassword
    storage: { storageSizeGB: 32 }
    backup: { backupRetentionDays: 7, geoRedundantBackup: 'Disabled' }
    highAvailability: { mode: 'Disabled' }
  }
}

resource postgresAllowAzure 'Microsoft.DBforPostgreSQL/flexibleServers/firewallRules@2024-08-01' = {
  parent: postgres
  name: 'AllowAzureServices'
  properties: { startIpAddress: '0.0.0.0', endIpAddress: '0.0.0.0' }
}

resource coffeeshopDb 'Microsoft.DBforPostgreSQL/flexibleServers/databases@2024-08-01' = {
  parent: postgres
  name: 'coffeeshop'
}

// ---------- Container Apps ----------
resource environment 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: '${prefix}-env'
  location: location
  properties: {
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: logs.properties.customerId
        sharedKey: logs.listKeys().primarySharedKey
      }
    }
  }
}

var kafkaEnv = [
  { name: 'Kafka__BootstrapServers', value: '${eventHubs.name}.servicebus.windows.net:9093' }
  { name: 'Kafka__ConnectionString', secretRef: 'kafka-connection' }
]

// The one deployable (modular monolith, D1). T11 reworks this into the final, sub-$100/month setup.
resource hostApp 'Microsoft.App/containerApps@2024-03-01' = if (deployApps) {
  name: 'host'
  location: location
  identity: { type: 'UserAssigned', userAssignedIdentities: { '${identity.id}': {} } }
  dependsOn: [acrPull]
  properties: {
    managedEnvironmentId: environment.id
    configuration: {
      ingress: { external: true, targetPort: 8080 }
      registries: [{ server: registry.properties.loginServer, identity: identity.id }]
      secrets: [
        { name: 'db', value: 'Host=${postgres.properties.fullyQualifiedDomainName};Database=${coffeeshopDb.name};Username=${postgresAdminLogin};Password=${postgresAdminPassword};Ssl Mode=Require' }
        { name: 'kafka-connection', value: eventHubsAuth.listKeys().primaryConnectionString }
      ]
    }
    template: {
      containers: [{
        name: 'host'
        image: '${registry.properties.loginServer}/coffee-shop/host:${imageTag}'
        resources: { cpu: json('0.5'), memory: '1Gi' }
        env: concat([{ name: 'ConnectionStrings__coffeeshop', secretRef: 'db' }], kafkaEnv)
        probes: [{ type: 'Liveness', httpGet: { path: '/alive', port: 8080 } }]
      }]
      // Module consumers live in the host, so one replica keeps reading topics.
      scale: { minReplicas: 1, maxReplicas: 2 }
    }
  }
}

output registryLoginServer string = registry.properties.loginServer
output hostUrl string = deployApps ? 'https://${hostApp!.properties.configuration.ingress.fqdn}' : ''
