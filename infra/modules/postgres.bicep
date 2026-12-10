// PostgreSQL Flexible Server, Burstable B1ms, PG 17, private access only, Entra ID authentication only
// (no admin password anywhere), database `coffeeshop` (schema per module, created by `migrate`).
param location string
param tags object
param name string
param subnetId string
param privateDnsZoneId string
@description('Entra administrator: object id of the owner or an admin group (runs pg-bootstrap.sql).')
param adminObjectId string
param adminPrincipalName string
@allowed([ 'User', 'Group', 'ServicePrincipal' ])
param adminPrincipalType string = 'User'
@description('Managed identity that runs `bootstrap-db` from inside the VNet (second Entra administrator).')
param bootstrapIdentityPrincipalId string
param bootstrapIdentityName string

resource server 'Microsoft.DBforPostgreSQL/flexibleServers@2024-08-01' = {
  name: name
  location: location
  tags: tags
  sku: { name: 'Standard_B1ms', tier: 'Burstable' }
  properties: {
    version: '17'
    storage: { storageSizeGB: 32, autoGrow: 'Disabled' }
    backup: { backupRetentionDays: 35, geoRedundantBackup: 'Disabled' }
    highAvailability: { mode: 'Disabled' }
    network: {
      delegatedSubnetResourceId: subnetId
      privateDnsZoneArmResourceId: privateDnsZoneId
      publicNetworkAccess: 'Disabled'
    }
    authConfig: {
      activeDirectoryAuth: 'Enabled'
      passwordAuth: 'Disabled'
      tenantId: tenant().tenantId
    }
  }
}

resource admin 'Microsoft.DBforPostgreSQL/flexibleServers/administrators@2024-08-01' = {
  parent: server
  name: adminObjectId
  properties: {
    principalName: adminPrincipalName
    principalType: adminPrincipalType
    tenantId: tenant().tenantId
  }
}

resource bootstrapAdmin 'Microsoft.DBforPostgreSQL/flexibleServers/administrators@2024-08-01' = {
  parent: server
  name: bootstrapIdentityPrincipalId
  properties: {
    principalName: bootstrapIdentityName
    principalType: 'ServicePrincipal'
    tenantId: tenant().tenantId
  }
  dependsOn: [ admin ] // one administrator operation at a time
}

resource database 'Microsoft.DBforPostgreSQL/flexibleServers/databases@2024-08-01' = {
  parent: server
  name: 'coffeeshop'
  properties: { charset: 'UTF8', collation: 'en_US.utf8' }
  dependsOn: [ bootstrapAdmin ]
}

output fqdn string = server.properties.fullyQualifiedDomainName
output name string = server.name
output id string = server.id
