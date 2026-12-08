// The host's user-assigned managed identity. An extracted module gets its own (T44).
param location string
param tags object
param name string = 'id-coffeeshop-host'

resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: name
  location: location
  tags: tags
}

output id string = identity.id
output name string = identity.name
output principalId string = identity.properties.principalId
output clientId string = identity.properties.clientId
