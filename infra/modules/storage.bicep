// StorageV2 LRS, no shared key access; containers for menu images, receipts and exports.
param location string
param tags object
param name string
param hostPrincipalId string

resource account 'Microsoft.Storage/storageAccounts@2023-05-01' = {
  name: name
  location: location
  tags: tags
  kind: 'StorageV2'
  sku: { name: 'Standard_LRS' }
  properties: {
    accessTier: 'Hot'
    allowSharedKeyAccess: false
    allowBlobPublicAccess: false
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
    defaultToOAuthAuthentication: true
  }
}

resource blobs 'Microsoft.Storage/storageAccounts/blobServices@2023-05-01' = {
  parent: account
  name: 'default'
}

resource containers 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = [for container in [ 'menu-images', 'receipts', 'exports' ]: {
  parent: blobs
  name: container
  properties: { publicAccess: 'None' }
}]

// Receipts are kept 7 years (T26, plan §4.2): Cool after 30 days, Archive after a year, deleted after 7 years.
resource lifecycle 'Microsoft.Storage/storageAccounts/managementPolicies@2023-05-01' = {
  parent: account
  name: 'default'
  properties: {
    policy: {
      rules: [
        {
          name: 'receipts-retention'
          enabled: true
          type: 'Lifecycle'
          definition: {
            filters: { blobTypes: [ 'blockBlob' ], prefixMatch: [ 'receipts/' ] }
            actions: {
              baseBlob: {
                tierToCool: { daysAfterModificationGreaterThan: 30 }
                tierToArchive: { daysAfterModificationGreaterThan: 365 }
                delete: { daysAfterModificationGreaterThan: 2557 }
              }
            }
          }
        }
      ]
    }
  }
}

var blobContributor = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'ba92f5b4-2d11-453d-a403-e96b0029c9fe')

resource contributor 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: account
  name: guid(account.id, hostPrincipalId, blobContributor)
  properties: { roleDefinitionId: blobContributor, principalId: hostPrincipalId, principalType: 'ServicePrincipal' }
}

output blobEndpoint string = account.properties.primaryEndpoints.blob
