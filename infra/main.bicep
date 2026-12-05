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

param sqlAdminLogin string = 'cafeadmin'
@secure()
param sqlAdminPassword string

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

// ---------- Databases ----------
resource sql 'Microsoft.Sql/servers@2023-08-01' = {
  name: '${prefix}-sql-${suffix}'
  location: location
  properties: {
    administratorLogin: sqlAdminLogin
    administratorLoginPassword: sqlAdminPassword
    minimalTlsVersion: '1.2'
  }
}

resource sqlAllowAzure 'Microsoft.Sql/servers/firewallRules@2023-08-01' = {
  parent: sql
  name: 'AllowAzureServices'
  properties: { startIpAddress: '0.0.0.0', endIpAddress: '0.0.0.0' }
}

// Serverless General Purpose: pauses when idle, which suits a single shop's traffic.
resource sqlDbs 'Microsoft.Sql/servers/databases@2023-08-01' = [for db in ['catalog', 'ordering', 'payments']: {
  parent: sql
  name: db
  location: location
  sku: { name: 'GP_S_Gen5_1', tier: 'GeneralPurpose' }
  properties: { autoPauseDelay: 60, minCapacity: json('0.5') }
}]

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

resource inventoryDb 'Microsoft.DBforPostgreSQL/flexibleServers/databases@2024-08-01' = {
  parent: postgres
  name: 'inventory'
}

resource cosmos 'Microsoft.DocumentDB/databaseAccounts@2024-11-15' = {
  name: '${prefix}-cosmos-${suffix}'
  location: location
  kind: 'GlobalDocumentDB'
  properties: {
    databaseAccountOfferType: 'Standard'
    locations: [{ locationName: location, failoverPriority: 0 }]
    capabilities: [{ name: 'EnableServerless' }]
    consistencyPolicy: { defaultConsistencyLevel: 'Session' }
  }
}

resource loyaltyDb 'Microsoft.DocumentDB/databaseAccounts/sqlDatabases@2024-11-15' = {
  parent: cosmos
  name: 'loyalty'
  properties: { resource: { id: 'loyalty' } }
}

// The 'accounts' container is created by the Loyalty service at startup, so its partition key
// always matches the EF Core model.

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

var sqlConnection = 'Server=tcp:${sql.properties.fullyQualifiedDomainName},1433;User ID=${sqlAdminLogin};Password=${sqlAdminPassword};Encrypt=True;Database='
var kafkaEnv = [
  { name: 'Kafka__BootstrapServers', value: '${eventHubs.name}.servicebus.windows.net:9093' }
  { name: 'Kafka__ConnectionString', secretRef: 'kafka-connection' }
]

var apps = [
  {
    name: 'catalog'
    project: 'CoffeeShop.Catalog.Api'
    external: false
    secrets: [{ name: 'db', value: '${sqlConnection}catalog' }]
    env: [{ name: 'ConnectionStrings__CatalogDb', secretRef: 'db' }]
  }
  {
    name: 'ordering'
    project: 'CoffeeShop.Ordering.Api'
    external: false
    secrets: [{ name: 'db', value: '${sqlConnection}ordering' }]
    env: [
      { name: 'ConnectionStrings__OrderingDb', secretRef: 'db' }
      { name: 'Services__Catalog', value: 'http://catalog' }
    ]
  }
  {
    name: 'payments'
    project: 'CoffeeShop.Payments.Api'
    external: false
    secrets: [{ name: 'db', value: '${sqlConnection}payments' }]
    env: [{ name: 'ConnectionStrings__PaymentsDb', secretRef: 'db' }]
  }
  {
    name: 'inventory'
    project: 'CoffeeShop.Inventory.Api'
    external: false
    secrets: [{ name: 'db', value: 'Host=${postgres.properties.fullyQualifiedDomainName};Database=inventory;Username=${postgresAdminLogin};Password=${postgresAdminPassword};Ssl Mode=Require' }]
    env: [{ name: 'ConnectionStrings__InventoryDb', secretRef: 'db' }]
  }
  {
    name: 'loyalty'
    project: 'CoffeeShop.Loyalty.Api'
    external: false
    secrets: [{ name: 'db', value: cosmos.listConnectionStrings().connectionStrings[0].connectionString }]
    env: [{ name: 'ConnectionStrings__LoyaltyDb', secretRef: 'db' }]
  }
  {
    name: 'gateway'
    project: 'CoffeeShop.Gateway'
    external: true
    secrets: []
    env: [
      { name: 'ReverseProxy__Clusters__catalog__Destinations__d1__Address', value: 'http://catalog' }
      { name: 'ReverseProxy__Clusters__ordering__Destinations__d1__Address', value: 'http://ordering' }
      { name: 'ReverseProxy__Clusters__payments__Destinations__d1__Address', value: 'http://payments' }
      { name: 'ReverseProxy__Clusters__inventory__Destinations__d1__Address', value: 'http://inventory' }
      { name: 'ReverseProxy__Clusters__loyalty__Destinations__d1__Address', value: 'http://loyalty' }
    ]
  }
]

resource containerApps 'Microsoft.App/containerApps@2024-03-01' = [for app in apps: if (deployApps) {
  name: app.name
  location: location
  identity: { type: 'UserAssigned', userAssignedIdentities: { '${identity.id}': {} } }
  dependsOn: [acrPull]
  properties: {
    managedEnvironmentId: environment.id
    configuration: {
      ingress: { external: app.external, targetPort: 8080 }
      registries: [{ server: registry.properties.loginServer, identity: identity.id }]
      secrets: concat(app.secrets, app.name == 'gateway' ? [] : [
        { name: 'kafka-connection', value: eventHubsAuth.listKeys().primaryConnectionString }
      ])
    }
    template: {
      containers: [{
        name: app.name
        image: '${registry.properties.loginServer}/coffee-shop/${app.name}:${imageTag}'
        resources: { cpu: json('0.25'), memory: '0.5Gi' }
        env: concat(app.env, app.name == 'gateway' ? [] : kafkaEnv)
        probes: [{ type: 'Liveness', httpGet: { path: '/health', port: 8080 } }]
      }]
      // Services with Kafka consumers keep one replica running so they keep reading topics.
      scale: { minReplicas: 1, maxReplicas: 3 }
    }
  }
}]

output registryLoginServer string = registry.properties.loginServer
output gatewayUrl string = deployApps ? 'https://${containerApps[5].properties.configuration.ingress.fqdn}' : ''
