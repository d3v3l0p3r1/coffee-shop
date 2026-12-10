// Container registry, Basic, no admin user; the app identities (API host, PWA hosts) pull with AcrPull.
param location string
param tags object
param name string
param pullPrincipalIds array

resource acr 'Microsoft.ContainerRegistry/registries@2023-07-01' = {
  name: name
  location: location
  tags: tags
  sku: { name: 'Basic' }
  properties: {
    adminUserEnabled: false
  }
}

var acrPull = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '7f951dda-4ed3-4680-a7ca-43fe172d538d')

resource pull 'Microsoft.Authorization/roleAssignments@2022-04-01' = [for principalId in pullPrincipalIds: {
  scope: acr
  name: guid(acr.id, principalId, acrPull)
  properties: { roleDefinitionId: acrPull, principalId: principalId, principalType: 'ServicePrincipal' }
}]

output loginServer string = acr.properties.loginServer
output id string = acr.id
